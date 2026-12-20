# 商品关联 · 操作人 UMC · 查询权限 实施方案（V2）

> 起因（2026-12-06）：用户指出"只有库存查询有商品详情，其他模块的商品没有"，
> 并要求「涉及商品 / 商品涉及库存」的模块，操作人员也要关联到 UMC 信息，同时注意查询权限。
>
> 前置：`CROSS_SYSTEM_LINKING.md`（V1，已完成 P0/P1/P2：PLM↔WMS 双向聚合 + 单据 links）。
> 本文是 V1 的扩展，**不重复** V1 已完成的内容。

---

## 0. 扫描结论（现状）

扫描 9 个系统共 **145 个菜单项**，其中涉及商品/库存的约 **60 项**。

### 0.1 商品详情接入现状

| 已接入 | 说明 |
|---|---|
| WMS 库存查询 | 商品名按钮 → `ProductDetailDrawer`（`/inventory`） |
| MES 工单 | `GET /api/workorder/{id}/plm-product` + 抽屉 |
| CRM 合同 | `GET /api/contract/{id}/plm-products` + `ContractPlmDrawer` |
| PLM 商品列表 | 实时仓储面板（`GET /api/product/{id}/wms-stock`） |

| 未接入 | 涉及商品的菜单 |
|---|---|
| **WMS 其余 37 项** | 入库、出库、盘点、头程、ASN、装箱单、提单、序列号、贴标、补货、RMA、质检、清关、计费、跨境档案、SKU 映射… |
| **OMS** | SKU 映射、订单管理、售后管理、库存规则 |
| **Retail** | 商城商品 `/mall/products` |
| **FIN** | 凭证、应收应付（仅有单据跳转 `RelatedLinks`） |

### 0.2 操作人字段现状

各系统只存**数字 UserId**，前端直接显示 `1`/`2`/`3`：

| 系统 | 操作人字段处数 | 典型字段 |
|---|---|---|
| WMS | 11 | `CreatedBy`、`Handler`、`Inspector`（如 `"demo-qc"` 字符串） |
| PLM | 9 | `CreatedBy`、`UpdatedBy` |
| MES | 9 | `CreatedBy`、`Operator` |
| CRM | 8 | `CreatedBy`、`OwnerId` |
| OMS | 5 | `CreatedBy` |
| FIN | 5 | `CreatedBy`、`ApprovedBy` |
| Retail | 5 | `CreatedBy` |

**根因**：UMC 的 `InternalUserController`（`/api/internal/users`）只有两个**写入**端点
（`POST retail` 建号、`POST adopt` 认领），**没有任何查询端点**。
其他系统即使想关联也拿不到用户数据 —— 这是必须先补的前置。

### 0.3 查询权限现状

- **WMS 有配置无应用**：`DataScopeController`（`/api/permissions/scopes`）能配
  货主/国家/仓/店铺范围，但 `InventoryController` / `InventoryService`
  **没有任何地方应用该范围过滤** —— 配了等于没配。
- **跨系统端点只校验 JWT**：`/api/plm/products/{id}`、`/api/product/{id}/wms-stock`
  有 `[Authorize]`，但登录用户可查**任意**商品，不受货主/仓范围限制。
- **其他系统无机制**：MES / CRM / OMS / FIN 完全没有数据权限。

---

## 1. 设计原则

1. **UMC 是唯一用户主数据源**（ADR-010）。操作人聚合一律**只读**，不改任何系统的写路径。
2. **失败降级不静默**：UMC 不可达时返回 `null` 并记录 `CrossSystemStatus`，
   前端显示「未知用户」而非数字 ID（数字 ID 对业务无意义）。
3. **权限先只读不拦截**（用户 2026-12-06 决策）：本轮实现「范围预检 + 诊断可见」，
   **不改变现有查询行为**（不 403、不隐藏数据），避免破坏演示数据与既有测试。
   拦截策略留待业务规则确认后单独启用（见 §6）。
4. **复用优先**：商品详情统一复用现有 `ProductDetailDrawer` + `api/plm-product`，
   操作人统一用 `UmcUserService`（写在 `OctopusCommon`，各系统引用）。
5. **不触碰**：P18 / MySQL；8 个历史坏 `package-lock.json`。

---

## 2. P0 — UMC 用户查询端点（必做前置）

### 2.1 接口契约

`POST /api/internal/users/batch`（与现有 `retail`/`adopt` 同控制器、同鉴权）

- **鉴权**：`X-Internal-Secret`（`InternalApiSecret.Resolve`，fail-closed）—— 与现有一致
- **请求**：`{ "userIds": [1,2,3] }`（上限 200，与 PLM batch 对齐）
- **响应**：

```json
{
  "code": 200, "msg": "ok",
  "data": [
    {
      "userId": 1, "userName": "admin", "nickName": "管理员",
      "deptId": 100, "deptName": "仓储部",
      "status": 1, "userType": "employee"
    }
  ]
}
```

- **只返回展示字段**，绝不返回 `PasswordHash` / `KcSub` / `Email` / `PhoneNumber` 等敏感项。
- 查不到的 ID **不报错**，直接不出现在 `data` 里（调用方按缺失处理）。
- `status != 1`（停用）照常返回，由调用方决定如何展示。

### 2.2 部门名取值（已确认）

`UserDept` 支持**多部门**，带 `IsPrimary` 标记。取主部门的写法与
`UserController.cs:53-59` 保持一致，避免两处逻辑分叉：

```csharp
var primaryDept = await db.UserDepts
    .Where(ud => userIds.Contains(ud.UserId))
    .OrderByDescending(ud => ud.IsPrimary)   // 主部门优先
    .GroupBy(ud => ud.UserId)
    .Select(g => g.First())
    .ToListAsync();
// 再 join Dept 取 DeptName
```

> 避免 N+1：一次性按 `userIds` 批量查 `UserDepts` 并 `GroupBy` 取主部门，
> 不要在循环里逐个查。

### 2.3 涉及文件

- `OctopusUMC/src/OctopusUMC.Api/Controllers/InternalUserController.cs` — 新增 `Batch`
- `OctopusUMC/src/OctopusUMC.Api/DTOs/` — 新增 `InternalUserDto` / `InternalUserBatchRequest`
- 响应风格沿用现有 `ApiResponse<T>`（`code` / `msg` / `data`）

### 2.4 共享客户端（各系统复用）

`OctopusCommon/Services/UmcUserService.cs`（放 Common，与 `CrossSystemStatus` 同级）：

```csharp
public sealed record UmcUserSnapshot(long UserId, string UserName, string NickName,
    long? DeptId, string? DeptName, int Status, string UserType);

public sealed class UmcUserService(IHttpClientFactory factory, IConfiguration config,
    ILogger<UmcUserService> logger)
{
    public Task<IReadOnlyList<UmcUserSnapshot>> GetBatchAsync(IEnumerable<long> userIds);
    public Task<UmcUserSnapshot?> GetAsync(long userId);
}
```

- 配置键：`Webhooks:UmcBaseUrl` + `InternalApi:SharedSecret`（各系统 appsettings 补齐）
- **3s 超时 + 失败返回空列表**（与 `PlmProductService` 完全一致的降级策略）
- 记录 `CrossSystemStatus.Record("<sys>", "UMC", ...)`，纳入 `/health/cross-system`

---

## 3. P1 — 操作人关联 UMC

### 3.1 做法：查询时聚合（不改写路径）

各系统**不改** `CreatedBy` 等字段的写入逻辑，只在**查询返回 DTO 时**批量补 `operatorName` / `operatorDept`：

1. 服务层收集本页所有操作人 ID → `UmcUserService.GetBatchAsync` 一次拉取（避免 N+1）
2. DTO 增加 `createdByName`、`createdByDept`（或对应 `handlerName` / `inspectorName`）
3. 前端列改为显示 `姓名（部门）`，缺失时显示「未知用户」

### 3.2 优先级（按业务可见度）

| 优先级 | 系统 | 字段 | 页面 |
|---|---|---|---|
| 高 | WMS | `CreatedBy`、`Handler`、`Inspector` | 入库/出库/盘点/清关异常/质检 |
| 高 | MES | `CreatedBy`、`Operator` | 工单/采购/排程 |
| 高 | OMS | `CreatedBy` | 订单/售后 |
| 中 | CRM | `CreatedBy`、`OwnerId` | 合同/报价/客户 |
| 中 | PLM | `CreatedBy`、`UpdatedBy` | 商品/类目/物料 |
| 中 | FIN | `CreatedBy`、`ApprovedBy` | 凭证/应收应付 |
| 低 | Retail | `CreatedBy` | 商城商品 |

> 注：`Inspector = "demo-qc"` 这类**字符串**操作人需单独处理（无法按 ID 聚合），
> 建议保留原值显示，或在种子层改为真实 UserId。本轮**先保留原值**，避免破坏现有测试。

### 3.3 前端

各系统新增 `components/app/UserBadge.vue`（统一的「姓名（部门）」展示，缺失降级），
在表格列中复用。

---

## 4. P2 — 商品详情铺开

### 4.1 复用现有组件

- 前端：`ProductDetailDrawer.vue` + `api/plm-product`（WMS/MES/CRM 已有，OMS/Retail 需新建同构文件）
- 后端：`PlmProductService` + `PlmProductController`（`GET /api/plm/products/{id}`、`POST /batch`）

### 4.2 分批（按业务链路）

| 批次 | 范围 | 页面数 |
|---|---|---|
| P2-a | **WMS 出入库链**：入库、出库、盘点、ASN、头程 | ~6 |
| P2-b | **WMS 跨境单据**：装箱单、提单、序列号、贴标、清关、报关 | ~8 |
| P2-c | **WMS 逆向/计费**：RMA、质检、补货、计费、SKU 映射、跨境档案 | ~8 |
| P2-d | **OMS**：SKU 映射、订单、售后 | 3 |
| P2-e | **Retail**：商城商品 | 1 |
| P2-f | **FIN**：凭证、应收应付 | 2 |

**要点**：WMS 剩余 37 项里，凡列表含 `productName`/`productCode`/`sku` 的页面才接入；
纯单据页（提单、汇率、税率表）无商品字段，**跳过**。实际接入数会少于 37。

---

## 5. P3 — 查询权限（只读不拦截）

### 5.1 范围预检（不改变行为）

1. WMS 新增 `DataScopeService.GetEffectiveScopeAsync(userId)`，返回该用户的
   货主/仓/国家/店铺范围（无配置 = 全范围，保持现状）。
2. 库存查询、商品查询、跨系统端点（`/api/plm/products/*`、`/api/product/{id}/wms-stock`）
   在响应中**新增** `scope` 诊断字段：
   ```json
   { "code":200, "data":{...}, "scope": { "restricted": false, "owners":[...], "warehouses":[...] } }
   ```
3. **不拦截、不隐藏数据** —— 仅让「当前用户范围」与「是否越界」在响应与
   `/health/cross-system` 中可见。

### 5.2 前端可见

数据权限范围页（`/permissions`）与审计中心展示「当前生效范围」，
便于确认配置是否正确 —— 这是后续启用拦截的验证基础。

---

## 6. 后续（不在本轮）

- 启用**拦截**：超范围返回 403 或过滤结果。需先确认业务规则：
  - 范围是「按货主」还是「按仓」还是「两者取交集」？
  - 跨系统聚合（WMS 查 PLM）是否继承 WMS 侧范围？
  - 管理员/演示账号是否豁免？
- `Inspector` 等字符串操作人迁移为真实 UserId。

---

## 7. 验收标准

| 项 | 标准 |
|---|---|
| P0 | UMC batch 端点可按 ID 返回姓名/部门；密钥错误返回 401；不返回敏感字段；各系统 `UmcUserService` 3s 超时降级 |
| P1 | 涉及商品/库存的页面，操作人显示「姓名（部门）」而非数字 ID；UMC 不可达时显示「未知用户」不白屏 |
| P2 | 接入页面点击商品名可打开 PLM 详情抽屉；PLM 不可达时显示降级提示；`vue-tsc` + `vite build` 通过 |
| P3 | 响应含 `scope` 诊断；`/health/cross-system` 显示范围状态；**现有查询结果不变**（无 403、无数据减少） |
| 全局 | 各系统测试全绿；8 个坏 lock 0 改动；P18/MySQL 未触碰 |

---

## 8. 实施顺序与风险

```
P0（UMC 端点 + UmcUserService）
  └─> P1（操作人关联，7 系统）
        └─> P2（商品详情，6 批次）
              └─> P3（权限只读）
```

**风险点**：
- P1 涉及 7 个系统 DTO 改动，需逐系统回归测试（建议每系统单独 commit）
- P2 页面多，建议每批次单独 commit，出问题易回退
- P3 只读不改行为，**必须确认现有测试不因新增字段失败**

**提交策略**：按 P0/P1/P2-a..f/P3 分批提交，每批验证后提交。

---

## 9. 实施记录（2026-12-07）

### P0 已完成：UMC 批量用户读接口 + 共享客户端

| 文件 | 内容 |
|---|---|
| `OctopusUMC/src/OctopusUMC.Api/DTOs/InternalUserDto.cs` | 只含展示字段（UserId/UserName/NickName/DeptId/DeptName/Status/UserType），**不含**密码哈希、KcSub、手机号、邮箱 |
| `OctopusUMC/src/OctopusUMC.Api/Controllers/InternalUserController.cs` | 新增 `POST /api/internal/users/batch`，`X-Internal-Secret` 鉴权，主部门取 `UserDept.IsPrimary` |
| `OctopusCommon/Services/UmcUserService.cs` | 各系统共用；3s 超时、单批 ≤200、失败登记 `CrossSystemStatus`、缺密钥 fail-closed 返回空 |
| `OctopusUMC/tests/OctopusUMC.Api.Tests/InternalUserBatchTests.cs` | 7 项：主部门选择、敏感字段不外泄、密钥错误 401、非法 ID 空列表、客户端签名/解析/降级 |

验收：UMC 全量 **187** 项测试通过（含新增 7 项）。

### P1 已完成：操作人显示「姓名（部门）」

- `OctopusCommon/Services/OperatorDirectory.cs`：`IOperatorStamped` + `FillOperatorsAsync`，一页一次批量解析，避免 N+1。
- 实体侧加 3 个 `[NotMapped]` 展示字段：`CreatedByName` / `CreatedByDept` / `CreatedByDisplay`。
- 已接入（后端聚合 + 前端 `UserBadge`）：

| 系统 | 页面 | 列表方法 |
|---|---|---|
| WMS | 入库、出库、盘点 | `InboundService` / `OutboundService` / `StocktakeService` |
| WMS | 调拨、回布（仅后端，暂无独立页面） | `MovementService` / `FabricArrivalService` |
| MES | 生产工单、采购单 | `WorkOrderService` / `PurchaseOrderService` |
| OMS | 订单、售后 | `OrderService` / `AfterSaleService` |

UMC 不可达时前端显示「未知用户」，不再裸露数字 ID。

### P2 已完成：商品详情抽屉铺开

- 把 WMS 私有 `PlmProductService` 提升为 `OctopusCommon/Services/PlmProductService.cs`（带 `source` 参数），WMS/OMS 共用，避免两套实现漂移。
- OMS 新增 `Controllers/PlmProductController.cs`（`/api/plm/products/{id}`、`/batch`），前端不直连 PLM、不下发 PLM 密钥。

| 系统 | 已接入页面 |
|---|---|
| WMS | 库存查询、库存共享、入库、出库、盘点、ASN、装箱单、序列号追溯、贴标换标 |
| MES | 生产工单 |
| OMS | 订单详情、售后详情 |
| CRM | 合同（V1 已有 `ContractPlmDrawer`） |

抽屉统一显示：主图/类目/状态、商品属性、SKU 清单（售价/成本/**库存**/条码/销售属性）、扩展信息，并提供「在 PLM 打开」。

### P3 已完成：数据权限只读诊断

- `DataScopeService.GetEffectiveScopeAsync()`：回答「若启用拦截会限制成什么样」，**不拦截、不隐藏**。
- 库存列表/总览/低库存/跨境总览/批量商品、商品详情响应新增 `scope` 字段。
- 数据权限页展示当前用户生效范围；`/health/cross-system` 附带范围状态。

### 待办（本轮未做）

- 启用**拦截**（需先确认按货主/按仓/交集、跨系统是否继承、管理员豁免）。
- `Inspector` 等字符串操作人迁移为真实 UserId。
- Retail `/mall/products` 已能通过选品弹窗读 PLM，未再加抽屉。
- FIN 无商品级页面，未接入。

### 回归结果

| 项 | 结果 |
|---|---|
| OctopusUMC.Api.Tests | 187 通过 |
| OctopusWMS.Api.Tests | 240 通过 |
| OctopusMES.Api.Tests | 138 通过 |
| OctopusOMS.Api.Tests | 80 通过 |
| WMS/MES/OMS `vue-tsc --noEmit` | 全部 0 错误 |
| 8 个坏 `package-lock.json` | 0 改动 |
| P18/MySQL | 未触碰 |
