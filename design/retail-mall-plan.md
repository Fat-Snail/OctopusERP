# Retail To-C 商品商场 实现计划

> **面向 AI 代理的工作者：** 必需子技能：使用 subagent-driven-development（推荐）。
> 逐任务实现此计划。步骤使用复选框（`- [ ]`）语法跟踪进度。

**目标：** 在零售域落地一个小型 To-C 商品商场——店主侧商品管理/上架/库存锁定，顾客侧登录浏览在售商品。

**架构：** Retail 作为商场主域；从 PLM 读商品主数据、调 WMS 冻结/释放库存，Retail 仅存可售快照。库存事实在 WMS。

**技术栈：** .NET 11 + EF Core(SQLite) + Road        + Vue3/Vite；跨系统用 `IHttpClientFactory` + `X-Internal-Secret`。

**上下文文件：** 规格 `design/retail-mall.md`。

> **本计划对规格 §13 的落地修正（前置）：** WMS 现有 `PUT /api/inventory/{id}/freeze` 是 `[Authorize]`（要 Keycloak JWT，Retail 服务端直连拿不到对应 audience），且是**绝对值覆写** `LockedQuantity`（会踩掉 OMS 等其它消费方的锁）。因此计划第一步在 WMS 补两个 `X-Internal-Secret` 内部端点：①按 PlmProductId 查库存行；②**增量**冻结/释放。Retail 侧改用增量冻结。务必先做 Task 0。

---

## 文件结构总览

| # | 文件 | 动作 | 预估行 |
|---|---|---|---|
| 0 | `OctopusWMS/src/OctopusWMS.Api/Controllers/InventoryController.cs` | 改（+2 端点） | +55 |
| 0 | `OctopusWMS/src/OctopusWMS.Api/Services/InventoryService.cs` | 改（+2 方法） | +45 |
| 0 | `OctopusWMS/tests/OctopusWMS.Api.Tests/InventoryInternalTests.cs` | 建 | ~120 |
| 1 | `OctopusRetail/src/OctopusRetail.Api/Persistence/Entities.cs` | 改（+2 实体+接口实现） | +50 |
| 1 | `OctopusRetail/src/OctopusRetail.Api/Persistence/RetailDbContext.cs` | 改（2 DbSet+配置） | +45 |
| 1 | `OctopusRetail/src/OctopusRetail.Api/Persistence/RetailDbSeeder.cs` | 改（1 种子） | +20 |
| 2 | `.../Services/PlmClient.cs` | 建 | ~80 |
| 2 | `.../Services/WmsClient.cs` | 建 | ~90 |
| 2 | `.../Dtos/MallDtos.cs`（含客户端 DTO） | 建 | ~110 |
| 2 | `OctopusRetail/tests/.../MallClientTests.cs` | 建 | ~110 |
| 3 | `.../Services/MallService.cs` | 建（自主添加+查询） | ~120 |
| 4 | `.../Services/MallService.cs` | 改（PLM 选品/下架/改量） | +130 |
| 4 | `OctopusRetail/tests/.../MallServiceTests.cs` | 建 | ~180 |
| 5 | `.../Controllers/MallController.cs` | 建 | ~120 |
| 5 | `.../Program.cs` | 改（注册） | +15 |
| 6 | `OctopusRetail/web/OctopusRetail.Web/src/api/mall.ts` | 建 | ~70 |
| 6 | `.../views/MallManageView.vue` | 建 | ~220 |
| 6 | `.../views/StorefrontView.vue` | 建 | ~130 |
| 6 | `.../router/index.ts`、`App.vue` | 改（路由+导航） | +40 |

> 实体类名沿用仓库真实拼写 `Retail*` / `TenantId`；接口 `ITenantScoped`（见 `Entities.cs:86`）。

---

## 接口契约（实现必须严格对齐）

### 实体（Task 1 产出）
```csharp
public class RetailMallProduct : ITenantScoped
{
    public long Id { get; set; }
    public string TenantId { get; set; } = string.Empty;          // ITenantScoped
    public string SourceType { get; set; } = "self";              // self | plm
    public long? PlmProductId { get; set; }
    public long? PlmSkuId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? MainImage { get; set; }
    public decimal Price { get; set; }
    public decimal? CostPrice { get; set; }
    public string? Barcode { get; set; }
    public string Status { get; set; } = "draft";                 // draft | listed | offline
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public RetailMallStock? Stock { get; set; }
}

public class RetailMallStock : ITenantScoped
{
    public long Id { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public long MallProductId { get; set; }
    public long? WmsInventoryId { get; set; }
    public string? ProductCode { get; set; }
    public decimal AvailableQty { get; set; }
    public decimal LockedQty { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public RetailMallProduct? Product { get; set; }
}
```

### DTO（Task 2 产出，`Dtos/MallDtos.cs`）
```csharp
// —— 前端请求 ——
public class CreateSelfProductRequest { public string Name; public string? Description; public string? MainImage; public decimal Price; public decimal AvailableQty; }
public class ListFromPlmRequest { public long PlmProductId; public long PlmSkuId; public string Name; public decimal Price; public decimal LockQty; }
public class UpdateProductRequest { public string? Name; public string? Description; public string? MainImage; public decimal? Price; }
public class UpdateStockRequest { public decimal AvailableQty; }

// —— 跨系统客户端 DTO ——
public class PlmProductDto { public long ProductId; public string ProductName; public string? Description; public string? MainImage; public List<PlmSkuDto> Skus = new(); }
public class PlmSkuDto { public long SkuId; public string SkuCode; public string? Barcode; public decimal Price; public decimal? CostPrice; }
public class WmsInventoryRow { public long InventoryId; public string ProductCode; public decimal Quantity; public decimal LockedQty; public decimal AvailableQty; public long WarehouseId; }

// —— 响应 ——
public class MallProductResponse { public long Id; public string SourceType; public string Name; public string? MainImage; public decimal Price; public string Status; public decimal AvailableQty; public decimal LockedQty; public string? PlmSkuCode; }
```

### WMS 内部端点（Task 0 产出）
```
GET  /api/inventory/internal/by-product/{plmProductId}
  → { code, msg, data: WmsInventoryRow[] }   鉴权头：X-Internal-Secret
POST /api/inventory/internal/{id}/freeze-delta  body { delta }
  → { code, msg, data: WmsInventoryRow }     鉴权头：X-Internal-Secret；失败 code=400（超界）
```

### 客户端（Task 2 产出）
```csharp
public class PlmClient {
    Task<PlmProductDto?> GetProductAsync(long productId, CancellationToken ct);
}
public class WmsClient {
    Task<List<WmsInventoryRow>> GetRowsByProductAsync(long plmProductId, CancellationToken ct);
    Task<WmsInventoryRow?> FreezeDeltaAsync(long inventoryId, decimal delta, CancellationToken ct);
}
```

### MallService（Task 3/4 产出）
```csharp
Task<List<MallProductResponse>> ListProductsAsync(CancellationToken ct);
Task<List<MallProductResponse>> ListCatalogAsync(CancellationToken ct);         // 仅 listed
Task<MallProductResponse?> GetProductAsync(long id, bool listedOnly, CancellationToken ct);
Task<RetailMallProduct> AddSelfAsync(CreateSelfProductRequest req, CancellationToken ct);
Task<RetailMallProduct> ListFromPlmAsync(ListFromPlmRequest req, CancellationToken ct);
Task UpdateProductAsync(long id, UpdateProductRequest req, CancellationToken ct);
Task UpdateStockAsync(long id, UpdateStockRequest req, CancellationToken ct);
Task OfflineAsync(long id, CancellationToken ct);
```

---

## Task 0：WMS 内部端点（前置，必须先做）

**文件：**
- 修改：`OctopusWMS/src/OctopusWMS.Api/Controllers/InventoryController.cs`
- 修改：`OctopusWMS/src/OctopusWMS.Api/Services/InventoryService.cs`
- 测试：`OctopusWMS/tests/OctopusWMS.Api.Tests/InventoryInternalTests.cs`

**依赖：** `OctopusCommon.Security.InternalApiSecret`（WMS.csproj 已引用 OctopusCommon）、`InventoryService.FreezeAsync`（现有，绝对值语义，不直接复用）。

**产出：** 上文的两个 internal 端点。

- [ ] **步骤 1：InventoryService 加 `GetRowsByProductAsync` + `FreezeDeltaAsync`**
```csharp
public async Task<List<WmsInventoryRow>> GetRowsByProductAsync(long plmProductId)
    => await db.Inventories.Where(x => x.PlmProductId == plmProductId)
        .Select(x => new WmsInventoryRow(x.InventoryId, x.ProductCode,
            x.Quantity, x.LockedQuantity, x.Quantity - x.LockedQuantity, x.WarehouseId)).ToListAsync();

public async Task<WmsInventoryRow?> FreezeDeltaAsync(long inventoryId, decimal delta)
{
    var inv = await db.Inventories.FindAsync(inventoryId);
    if (inv is null) return null;
    var target = inv.LockedQuantity + delta;                 // 增量：不踩别人锁
    if (target < 0 || target > inv.Quantity) return null;    // 超界
    inv.LockedQuantity = target;
    inv.UpdatedAt = DateTime.UtcNow;
    await db.SaveChangesAsync();
    return new WmsInventoryRow(inv.InventoryId, inv.ProductCode,
        inv.Quantity, inv.LockedQuantity, inv.Quantity - inv.LockedQuantity, inv.WarehouseId);
}
```
（`WmsInventoryRow` record 放到 WMS 的某个 DTO 文件；字段与 Retail 侧一致。）

- [ ] **步骤 2：InventoryController 加两个端点（action 级 `[AllowAnonymous]` 覆盖类级 `[Authorize]`）**
```csharp
private string? SharedSecret => InternalApiSecret.Resolve(Configuration config, env);
// 注入 IConfiguration config、IHostEnvironment env（构造函数加两个参数）
private bool Authorized() =>
    InternalApiSecret.Matches(Request.Headers["X-Internal-Secret"].FirstOrDefault(), SharedSecret);

[HttpGet("internal/by-product/{plmProductId:long}")]
[AllowAnonymous]
public async Task<IActionResult> InternalByProduct(long plmProductId)
{
    if (SharedSecret is null) return StatusCode(403, new { code = 403, msg = "内部接口未配置" });
    if (!Authorized()) return Unauthorized(new { code = 401, msg = "无权访问" });
    return Ok(new { code = 200, msg = "ok", data = await svc.GetRowsByProductAsync(plmProductId) });
}

[HttpPost("internal/{id:long}/freeze-delta")]
[AllowAnonymous]
public async Task<IActionResult> FreezeDelta(long id, [FromBody] FreezeDeltaRequest req)
{
    if (SharedSecret is null) return StatusCode(403, new { code = 403, msg = "内部接口未配置" });
    if (!Authorized()) return Unauthorized(new { code = 401, msg = "无权访问" });
    var data = await svc.FreezeDeltaAsync(id, req.Delta);
    if (data is null) return Ok(new { code = 400, msg = "冻结量超界" });
    return Ok(new { code = 200, msg = "ok", data });
}
public record FreezeDeltaRequest(decimal Delta);
```
构造函数需加 `IConfiguration config, IHostEnvironment env` 参数。

- [ ] **步骤 3：写测试并先跑失败**
  测试点：无 `X-Internal-Secret` → 401；正确密钥 + 增量冻结 → `LockedQuantity` 变化；超界 → 400。
  运行：`/usr/local/share/dotnet/dotnet test OctopusWMS/tests/OctopusWMS.Api.Tests --filter "FullyQualifiedName~InventoryInternalTests" -v minimal`
  预期：先 FAIL（端点/方法未定义），实现后 PASS。

- [ ] **步骤 4：Commit** `feat(wms): add internal-secret inventory lookup and delta-freeze endpoints`

---

## Task 1：Retail 数据模型

**文件：** 修改 `Persistence/Entities.cs`、`Persistence/RetailDbContext.cs`、`Persistence/RetailDbSeeder.cs`

**依赖：** `ITenantScoped`（`Entities.cs:86`）；`TenantFilterGuard.EnsureAllTenantScopedEntitiesAreFiltered`（漏配过滤器会构建失败）。

- [ ] **步骤 1：在 Entities.cs 追加 §接口契约 的 2 个实体（实现 `ITenantScoped`）。**
- [ ] **步骤 2：DbContext 注册**
```csharp
public DbSet<RetailMallProduct> MallProducts => Set<RetailMallProduct>();
public DbSet<RetailMallStock> MallStocks => Set<RetailMallStock>();
// OnModelCreating 内：
b.Entity<RetailMallProduct>(e => {
    e.ToTable("retail_mall_product");
    e.HasKey(x => x.Id);
    e.Property(x => x.Id).ValueGeneratedOnAdd();
    e.Property(x => x.TenantId).IsRequired().HasMaxLength(64);
    e.Property(x => x.SourceType).IsRequired().HasMaxLength(16);
    e.Property(x => x.Name).IsRequired().HasMaxLength(256);
    e.Property(x => x.Price).HasColumnType("decimal(18,2)");
    e.HasIndex(x => new { x.TenantId, x.Status });
    e.HasIndex(x => new { x.TenantId, x.PlmSkuId }).IsUnique();
    e.HasQueryFilter(x => CurrentTenantId != null && x.TenantId == CurrentTenantId);
});
b.Entity<RetailMallStock>(e => {
    e.ToTable("retail_mall_stock");
    e.HasKey(x => x.Id);
    e.Property(x => x.Id).ValueGeneratedOnAdd();
    e.Property(x => x.TenantId).IsRequired().HasMaxLength(64);
    e.Property(x => x.AvailableQty).HasColumnType("decimal(18,4)");
    e.Property(x => x.LockedQty).HasColumnType("decimal(18,4)");
    e.HasOne(x => x.Product).WithOne(x => x.Stock)
        .HasForeignKey<RetailMallStock>(x => x.MallProductId).OnDelete(DeleteBehavior.Cascade);
    e.HasIndex(x => new { x.TenantId, x.MallProductId }).IsUnique();
    e.HasQueryFilter(x => CurrentTenantId != null && x.TenantId == CurrentTenantId);
});
```
- [ ] **步骤 3：Seeder 加 1 条 self 商品 + 库存快照（用既有种子租户 TenantId）。**
- [ ] **步骤 4：** 运行 `dotnet build OctopusRetail/src/OctopusRetail.Api` 确认 `TenantFilterGuard` 不报错（漏过滤器即失败）。
- [ ] **步骤 5：Commit** `feat(retail): add mall product and stock entities with tenant scoping`
  > **注意（开发库）：** 新增表属 schema 变更，本地旧库不能用 EnsureCreated 迁移，需删库重建（见既有约定）。

---

## Task 2：跨系统客户端

**文件：** 建 `Services/PlmClient.cs`、`Services/WmsClient.cs`、`Dtos/MallDtos.cs`；测试 `MallClientTests.cs`。

**依赖：** `IHttpClientFactory`、`IConfiguration`（`Retail:PlmBaseUrl` / `Retail:WmsBaseUrl`）、`InternalApiSecret.Resolve/Matches`。

- [ ] **步骤 1：先写失败测试**（用自定义 `HttpMessageHandler` 记录请求、按路径回预设 JSON；注册 `IHttpClientFactory` 假工厂，模型照 `KeycloakUserSyncDispatcherTests` 的 FakeHandler 模式）。
```csharp
// PlmClientTests：GET {PlmBaseUrl}/api/product/5 返回 {code:200,data:{productId:5,skus:[...]}}
// 断言 client.GetProductAsync(5).Skus.Count == 1，且请求头带 X-Internal-Secret
```
- [ ] **步骤 2：实现 PlmClient/WmsClient**
```csharp
public class WmsClient(IHttpClientFactory f, IConfiguration c, IHostEnvironment env, ILogger<WmsClient> log)
{
    private string Base => c["Retail:WmsBaseUrl"] ?? "http://localhost:5005";
    private string? Secret => InternalApiSecret.Resolve(c, env);
    public async Task<List<WmsInventoryRow>> GetRowsByProductAsync(long plmProductId, CancellationToken ct)
    {
        var client = f.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Get, $"{Base}/api/inventory/internal/by-product/{plmProductId}");
        req.Headers.Add("X-Internal-Secret", Secret);
        var resp = await client.SendAsync(req, ct);
        var env2 = await resp.Content.ReadFromJsonAsync<Wrapper<List<WmsInventoryRow>>>(ct);
        return env2?.Data ?? new();
    }
    public async Task<WmsInventoryRow?> FreezeDeltaAsync(long inventoryId, decimal delta, CancellationToken ct) { /* POST {delta}，code!=200 返回 null */ }
}
```
- [ ] **步骤 3：跑测试** `dotnet test OctopusRetail/tests/OctopusRetail.Api.Tests --filter "FullyQualifiedName~MallClientTests" -v minimal`；实现后 PASS。
- [ ] **步骤 4：Commit** `feat(retail): add plm and wms internal clients for mall`
- [ ] **步骤 5：Program.cs 注册 `AddHttpClient()`（若未注册）+ `AddScoped<PlmClient>()`/`AddScoped<WmsClient>()`。**

---

## Task 3：MallService —— 自主添加 + 查询

**文件：** 建 `Services/MallService.cs`（先 ~120 行）；测试 `MallServiceTests.cs`。

**依赖：** `RetailDbContext`、`ITenantContext`、`CurrentUser`、PlmClient、WmsClient、`ILogger`。

- [ ] **步骤 1：写失败测试**（内存库 + fake clients）
```csharp
// AddSelfAsync 后：MallProducts 有 1 行 status=listed；MallStocks 有 1 行 AvailableQty==req.AvailableQty
// ListCatalogAsync 只返回 listed
```
- [ ] **步骤 2：实现 AddSelfAsync / ListProductsAsync / ListCatalogAsync / GetProductAsync**（`TenantId` 来自 `_tenant.TenantId`；`CreatedBy` 来自 `_currentUser.Sub`）。
```csharp
public async Task<RetailMallProduct> AddSelfAsync(CreateSelfProductRequest req, CancellationToken ct)
{
    var p = new RetailMallProduct { TenantId = TenantId, SourceType = "self", Name = req.Name.Trim(),
        Description = req.Description, MainImage = req.MainImage, Price = req.Price,
        Status = "listed", CreatedBy = Sub, CreatedAt = Now, UpdatedAt = Now };
    db.MallProducts.Add(p); await db.SaveChangesAsync(ct);
    db.MallStocks.Add(new RetailMallStock { TenantId = TenantId, MallProductId = p.Id,
        AvailableQty = req.AvailableQty, LockedQty = req.AvailableQty, UpdatedAt = Now });
    await db.SaveChangesAsync(ct);
    return p;
}
```
- [ ] **步骤 3：跑测试** → PASS。
- [ ] **步骤 4：Commit** `feat(retail): add mall service self-listing and catalog queries`

---

## Task 4：MallService —— PLM 选品冻结 / 改量 / 下架释放

**文件：** 改 `Services/MallService.cs`（+130 行）；扩充 `MallServiceTests.cs`（+核心断言）。

**依赖：** Task 2 的 `PlmClient`/`WmsClient`；Task 0 的增量冻结。

- [ ] **步骤 1：写失败测试（最关键）**
```csharp
// (a) 先冻结后落库：ListFromPlmAsync 成功后 fake WmsClient 记录了 FreezeDelta(invId, +lockQty)，且 DB 落了 listed 商品
// (b) 冻结失败不落库：WmsClient.FreezeDeltaAsync 返回 null → 服务抛错 → MallProducts 仍为空
// (c) 幂等：同 (TenantId, PlmSkuId) 二次 ListFromPlmAsync 返回同一行、不重复冻结
// (d) 下架：OfflineAsync 对 plm 商品调 FreezeDelta(-locked)，status→offline
// (e) 改量：plm 商品 newQty>old → FreezeDelta(+delta)；newQty<old → FreezeDelta(-delta)
```
- [ ] **步骤 2：实现** —— 严格顺序「先冻结、成功才落库」：
```csharp
public async Task<RetailMallProduct> ListFromPlmAsync(ListFromPlmRequest req, CancellationToken ct)
{
    var existing = await db.MallProducts.FirstOrDefaultAsync(x => x.PlmSkuId == req.PlmSkuId, ct);
    if (existing != null) return existing;                               // 幂等

    var plm = await plm.GetProductAsync(req.PlmProductId, ct)
        ?? throw new MallException("PLM 商品不存在");
    var sku = plm.Skus.FirstOrDefault(s => s.SkuId == req.PlmSkuId)
        ?? throw new MallException("PLM SKU 不存在");
    var rows = await wms.GetRowsByProductAsync(req.PlmProductId, ct);
    var row = rows.FirstOrDefault(r => r.ProductCode == sku.SkuCode)
        ?? throw new MallException("WMS 无该 SKU 库存");
    if (req.LockQty <= 0 || req.LockQty > row.AvailableQty) throw new MallException("库存不足");

    var frozen = await wms.FreezeDeltaAsync(row.InventoryId, req.LockQty, ct);
    if (frozen is null) throw new MallException("库存不足（冻结失败）");   // ← 失败不落库

    var p = new RetailMallProduct { TenantId = TenantId, SourceType = "plm",
        PlmProductId = req.PlmProductId, PlmSkuId = req.PlmSkuId,
        Name = string.IsNullOrWhiteSpace(req.Name) ? sku.SkuCode : req.Name,
        Price = req.Price, Barcode = sku.Barcode, CostPrice = sku.CostPrice,
        Status = "listed", CreatedBy = Sub, CreatedAt = Now, UpdatedAt = Now };
    db.MallProducts.Add(p); await db.SaveChangesAsync(ct);
    db.MallStocks.Add(new RetailMallStock { TenantId = TenantId, MallProductId = p.Id,
        WmsInventoryId = row.InventoryId, ProductCode = row.ProductCode,
        AvailableQty = req.LockQty, LockedQty = req.LockQty, UpdatedAt = Now });
    await db.SaveChangesAsync(ct);
    return p;
}
```
  `UpdateStockAsync`（plm 增量）、`OfflineAsync`（释放失败仅告警、仍置 offline）。
- [ ] **步骤 3：跑测试** → PASS（重点确认「冻结失败不落库」「幂等不重复冻结」）。
- [ ] **步骤 4：Commit** `feat(retail): source mall products from plm with wms delta-lock`

---

## Task 5：MallController + 注册

**文件：** 建 `Controllers/MallController.cs`；改 `Program.cs`。

**依赖：** `MallService`、`TenantAuthorization`（`GetRoleAsync`/`IsMemberAsync`）、`ITenantContext.TenantId`、`CurrentUser.Sub`。

- [ ] **步骤 1：实现控制器（路由 `api/retail/mall`，全部 `[Authorize]`）**
```csharp
[ApiController][Route("api/retail/mall")]
public class MallController(
    MallService svc, TenantAuthorization auth, ITenantContext tenant, CurrentUser currentUser) : ControllerBase
{
    private async Task<bool> CanManageAsync(CancellationToken ct) =>
        await auth.GetRoleAsync(currentUser.Sub, tenant.TenantId!, ct)
            is TenantAuthorization.RoleOwner or TenantAuthorization.RoleManager;

    private Task<bool> IsMemberAsync(CancellationToken ct) =>
        auth.IsMemberAsync(currentUser.Sub, tenant.TenantId!, ct);

    [HttpGet("products")]
    public async Task<ApiResponse<List<MallProductResponse>>> ListProducts(CancellationToken ct)
        => await CanManageAsync(ct)
            ? ApiResponse<List<MallProductResponse>>.Success(await svc.ListProductsAsync(ct))
            : ApiResponse<List<MallProductResponse>>.Fail("无权访问", 403);

    [HttpPost("products")] AddSelf(...);          // 先 CanManageAsync，否则 403
    [HttpPost("products/from-plm")] FromPlm(...);
    [HttpPut("products/{id:long}")] Update(...);
    [HttpPut("products/{id:long}/stock")] UpdateStock(...);
    [HttpPost("products/{id:long}/offline")] Offline(...);
    [HttpGet("products/{id:long}")] GetOne(...);    // 非 listed 仅 manager 可见

    [HttpGet("catalog")]
    public async Task<ApiResponse<List<MallProductResponse>>> Catalog(CancellationToken ct)
        => await IsMemberAsync(ct)
            ? ApiResponse<List<MallProductResponse>>.Success(await svc.ListCatalogAsync(ct))
            : ApiResponse<List<MallProductResponse>>.Fail("无权访问", 403);
}
```
  `MallException` → `ApiResponse.Fail(msg, 400)`。管理端点统一先 `CanManageAsync`，顾客端 `catalog` 用 `IsMemberAsync`（任意有效成员可看）。
- [ ] **步骤 2：Program.cs 注册 `AddScoped<MallService>();`。** 构建通过。
- [ ] **步骤 3：跑 `dotnet test OctopusRetail/tests/OctopusRetail.Api.Tests --filter "FullyQualifiedName~Mall" -v minimal`**（含 Task 3/4 的服务测试；控制器可加一个权限 403 用例）。
- [ ] **步骤 4：Commit** `feat(retail): expose mall management and catalog endpoints`

---

## Task 6：前端（retail-web）

**文件：** 建 `src/api/mall.ts`、`src/views/MallManageView.vue`、`src/views/StorefrontView.vue`；改 `src/router/index.ts`、`src/App.vue`。

- [ ] **步骤 1：`api/mall.ts`** 封装 `/api/retail/mall/*`（list/addSelf/fromPlm/update/updateStock/offline/getOne/catalog）。
- [ ] **步骤 2：`MallManageView.vue`** 商品列表 + 自主添加表单 + 从 PLM 选品弹窗（输入 PlmProductId/SkuId + 锁定量；P0 可先手填，P1 再做搜索与可用量展示）+ 改价/改量/下架。
- [ ] **步骤 3：`StorefrontView.vue`** 在售商品网格 + 详情 + 可售量，只读。
- [ ] **步骤 4：路由/导航**：「商品管理」`/mall/products`（manager/owner 可见）、「商城」`/mall`（登录可见）；按角色控制导航项。
- [ ] **步骤 5：类型检查** `export PATH="$HOME/.nvm/versions/node/v22.22.3/bin:$PATH"; cd OctopusRetail/web/OctopusRetail.Web && ./node_modules/.bin/vue-tsc --noEmit`（node 22）→ exit 0。
- [ ] **步骤 6：Commit** `feat(retail-web): add mall management and customer catalog pages`

---

## P1（打磨，可后置）
- [ ] PLM 选品弹窗：按关键字搜索商品、展示 SKU 与 WMS 可用量，替代手填。
- [ ] 释放失败告警落日志 + 人工对账入口（`OfflineAsync` 降级路径的可见化）。
- [ ] 商品图片上传（复用 `FileController` 上传，存 `MainImage`）。
- [ ] CI 前端矩阵若未含 retail-web 则补入。

---

## 验证基线
- 后端：`dotnet test OctopusWMS/tests/... --filter InventoryInternalTests`、`dotnet test OctopusRetail/tests/... --filter Mall` 全绿。
- 前端：`vue-tsc --noEmit`（node 22）exit 0。
- 关键回归：**冻结失败不落库**、**幂等不重复冻结**、**多租户隔离**、**顾客端只见 listed**。

## 执行方式
- **推荐：subagent-driven-development** —— 每个 Task 一个新子代理 + 两阶段审查（Task 0 独立子代理先做，因它改 WMS）。
- 或当前会话手动逐任务执行。