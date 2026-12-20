# WMS 通用仓储架构演进方案

> **目标**：让一套 WMS 同时承载前置仓、线边仓、跨境仓（含保税/海外仓/FBA/3PL），且模块具备通用性——
> 新增仓型**不改核心流程代码**，只配置能力集 + 挂接特性扩展。

> **定位**：本文是架构演进**方案**，不是缺陷清单。已确认的缺陷（FIX-01~09）见
> `WMS_CROSSBORDER_FIX_LIST.md`，其中 FIX-09 的漏网口径已在本次修复（commit `d3578e9`）。

---

## 0. 结论先行

**底座已经是通用的，跨境特性也已经分离得不错——真正缺的是「仓类型 → 行为」的中间层。**

| 判断 | 依据 |
| --- | --- |
| 库存模型通用 ✅ | `WmsInventory` 以 `仓库+库位+商品+批次+货主+库存属性` 六维定位，`StockType` 只是维度值 |
| 核心流程无跨境耦合 ✅ | `InboundService` / `MovementService` / `StocktakeService` 跨境相关代码 **0 处** |
| 跨境特性已独立成实体 ✅ | 报关商品、税费、清关单、头程单、汇率、合规规则、bonded 台账均为**独立实体**，未塞进核心单据 |
| 缺仓类型驱动层 ❌ | `WarehouseType` 只是**过滤条件**，不是**行为选择器**；无枚举、无白名单、无能力集 |
| 缺"特性外挂"边界 ⚠️ | 出库单实体带 6 处跨境字段（申报快照/实重/体积/目的国/Incoterm/税费），线边仓场景下恒为空 |
| 决策规则硬编码 ❌ | 履约路由的时效/运费/税率是 `switch` 写死的魔法数字，新增仓型必须改代码 |

**一句话**：现在能"装下"前置仓和线边仓，但代价是继续往核心实体堆字段 + 在服务里加 `if`。
三种仓型全部上线后再重构，成本会显著高于现在动手。

---

## 1. 现状证据

### 1.1 通用性做得好的部分

**核心库存模型**（`Persistence/Entities.cs:257`）：

```csharp
public class WmsInventory
{
    public long WarehouseId { get; set; }
    public long? LocationId { get; set; }
    public long? PlmProductId { get; set; }
    public long? BatchId { get; set; }     // P11 批次
    public long? OwnerId { get; set; }     // P11 货主
    public string StockType { get; set; }  // 库存属性（维度值，非跨境专属）
    public decimal Quantity { get; set; }
    public decimal LockedQuantity { get; set; }
    ...
}
```

`StockType` 已支持 `duty_paid / bonded / inspect / defect / return / unknown`，
且核心流程只认这个维度、不认"保税"语义——这是通用性的关键基础。

**跨境特性已是独立实体**（不是核心单据的字段堆）：

| 实体 | 职责 |
| --- | --- |
| `WmsCustomsProduct` | 报关商品（HS Code / 申报要素） |
| `WmsCustomsClearance` / `WmsClearanceException` | 清关单 / 清关异常 |
| `WmsHeadwayShipment` / `WmsHeadwayItem` | 头程单 |
| `WmsTaxRate` / `TaxQuote` | 税率 / 税费报价 |
| `WmsComplianceRule` | 合规规则 |
| `WmsBondedLedger` | 保税台账 |
| `WmsExchangeRate` / `WmsCurrencyAmount` | 汇率 / 多币种金额 |

这个分层是**对的**，应当保持。

### 1.2 真实缺口

**缺口 A：仓类型没有统一枚举与校验**

```csharp
// Entities.cs:199 —— 裸字符串，无枚举
public string WarehouseType { get; set; } = "domestic";

// WarehouseService.cs:33 —— 只兜底空值，不校验非法值
if (string.IsNullOrWhiteSpace(w.WarehouseType)) w.WarehouseType = "domestic";
```

仓类型取值（`domestic/bonded/overseas/fba/3pl`）散落在种子与各处比较中，
**没有 `WarehouseTypes` 常量类**（对比：`StockTypes` 已有）。

**缺口 B：仓类型是过滤条件，不是行为选择器**

```csharp
// ReplenishmentService.cs:27 —— 补货目标仓写死优先级
?? await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseType == "overseas")
?? await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseType == "bonded");
```

新增"前置仓"就必须改这段代码，而不是配一条规则。

**缺口 C：履约决策规则硬编码**

```csharp
// FulfillmentRouteService.cs:128-146 —— 时效/运费/税率全是 switch 魔法数字
private static decimal ShippingCost(string? warehouseType) => warehouseType switch
{
    "overseas" => 25m,
    "bonded" => 12m,
    _ => 40m,
};

private static decimal TaxRate(string? warehouseType, string destinationCountry) => warehouseType switch
{
    "overseas" => destinationCountry == "US" ? 5m : 15m,
    "bonded" => 8m,
    _ => 20m,
};
```

这些本应是**可配置规则**（`WmsFulfillmentRule` 实体已存在，且支持 `WarehouseType == "*"` 通配），
却退化成代码里的常量。

**缺口 D：出库单携带跨境字段**

`WmsOutboundOrder`（55 行）含 6 处跨境字段：
`DeclareInfoJson` / `PackageWeight` / `PackageVolume` / `DestinationCountry` / `Incoterm` / `EstimatedTaxAmount` / `TaxQuoteJson`。

线边仓/前置仓场景下这些恒为空——字段可空**不等于**通用，
通用性要求"字段不属于这个实体"。

**缺口 E：`StockType` 语义过载（设计上最需要想清楚的一点）**

当前 `StockType` 同时承担两类语义：

- **质量/可用状态**：inspect（待检）、defect（不良）、return（退运）
- **海关监管状态**：duty_paid（完税）、bonded（保税）

这两者**正交**：一件货可以既是 `bonded` 又是 `defect`（保税不良品）。
现在只能二选一，是建模层面的真实约束。
线边仓引入后还会叠加"待投产/在制"等状态，维度会继续膨胀。

---

## 2. 演进方案

### 阶段 0：夯实基础（低风险，可立即做）

**0.1 引入 `WarehouseTypes` 常量类 + 校验**

对齐 `StockTypes` 的做法：

```csharp
public static class WarehouseTypes
{
    public const string Domestic = "domestic";
    public const string Bonded = "bonded";
    public const string Overseas = "overseas";
    public const string Fba = "fba";
    public const string ThirdParty = "3pl";
    public const string Forward = "forward";     // 前置仓
    public const string LineSide = "line_side";  // 线边仓

    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase) { ... };
    public static string Normalize(string? type) => ...;
    public static bool IsValid(string? type) => ...;
}
```

创建/更新仓时校验非法值；替换散落的字符串比较。
**收益**：新增仓型只需加常量，不改逻辑。**风险**：极低。

**0.2 消除 `StockType` 硬编码**

`Entities.cs` 有 10 处 `= "duty_paid"` 默认值、`AsnService.cs:41` 等处裸字符串。
统一用 `StockTypes.DutyPaid`。

**0.3 履约规则配置化**

把 `FulfillmentRouteService` 的三个 `switch`（时效/运费/税率）迁到
`WmsFulfillmentRule` 表，保留代码作为**兜底默认值**（表中无匹配规则时使用）。
注意：这三处当前是**演示用魔法数字**，配置化前应先确认业务口径。

### 阶段 1：仓类型 → 能力集（核心改造）

**引入能力集，让流程按能力启停，而不是按仓型写 `if`：**

```csharp
public static class WarehouseCapabilities
{
    public const string BatchManagement = "batch";          // 批次管理
    public const string SerialManagement = "serial";        // 序列号管理
    public const string CustomsDeclaration = "customs";     // 跨境报关
    public const string BondedLedger = "bonded_ledger";     // 保税台账
    public const string MultiCurrency = "multi_currency";   // 多币种
    public const string LineSidePull = "line_side_pull";    // 线边拉动
    public const string ForwardReplenish = "forward_replenish"; // 前置补货
}

// 仓类型 → 能力集（可落库为配置表，也可用代码映射表起步）
public static IReadOnlySet<string> CapabilitiesOf(string warehouseType) => warehouseType switch
{
    WarehouseTypes.Bonded   => [Batch, CustomsDeclaration, BondedLedger, MultiCurrency],
    WarehouseTypes.Overseas => [Batch, CustomsDeclaration, MultiCurrency],
    WarehouseTypes.Forward  => [Batch, ForwardReplenish],
    WarehouseTypes.LineSide => [LineSidePull],
    _ => [Batch],
};
```

**流程侧用法**（替代 `if (warehouseType == "bonded")`）：

```csharp
if (capabilities.Contains(WarehouseCapabilities.CustomsDeclaration))
    await EnsureCustomsDocsAsync(order);
```

**收益**：新增仓型 = 加一行能力映射；跨境流程对非跨境仓**天然不触发**。
**风险**：中等，需梳理现有 `WarehouseType` 比较点（当前 5 处，量可控）。

### 阶段 2：跨境字段外挂

把出库单的跨境字段搬到独立实体：

```csharp
public class WmsOutboundCustomsInfo   // 一对一，仅跨境单才有
{
    public long OutboundId { get; set; }
    public string? DeclareInfoJson { get; set; }
    public decimal PackageWeight { get; set; }
    public decimal PackageVolume { get; set; }
    public string? DestinationCountry { get; set; }
    public string Incoterm { get; set; } = "DDP";
    public decimal EstimatedTaxAmount { get; set; }
    public string? TaxQuoteJson { get; set; }
}
```

核心出库单只留 `WarehouseId / StockType / Quantity / Status` 等通用字段。

**迁移要点**：ADR-007 列级自愈已验证可用；但字段搬迁涉及**读写两侧 + 前端契约 + 存量数据回填**，
应作为独立批次，配双写过渡期。

**风险**：中高（跨实体迁移 + 前端联动）。收益：核心单据真正干净。

### 阶段 3：库存状态维度正交化（最需业务确认）

把 `StockType` 拆成两个正交维度：

| 维度 | 取值 | 说明 |
| --- | --- | --- |
| `StockStatus`（质量/可用） | available / inspect / defect / return / in_production | 通用仓储语义 |
| `CustomsStatus`（海关监管） | duty_paid / bonded / none | 跨境语义，非跨境仓恒为 none |

**这一步必须先有业务结论**：现有 `StockType` 是**单值字段**，
拆维度意味着库存分账键从 1 个变 2 个——`StockLedgerService` 的
"按属性定位库存、绝不跨属性合并"逻辑、盘点范围、调拨约束、ASN 过账目标全部受影响。

**建议**：不要在阶段 0-2 顺手做。等前置仓/线边仓的真实状态需求明确后，
单独排期并做完整影响评估。

---

## 3. 前置仓 / 线边仓接入需要什么

代码里目前**完全没有**前置仓、线边仓概念（全文搜索无结果）。
接入时按阶段推进：

| 能力 | 依赖阶段 | 说明 |
| --- | --- | --- |
| 仓类型登记、列表筛选 | 阶段 0.1 | 加常量即可，`WarehouseService` 已支持按类型过滤 |
| 独立补货策略 | 阶段 1 | 能力集 + `WmsFulfillmentRule` 配置，替代 `ReplenishmentService` 硬编码 |
| 线边拉动（按工单/产线补料） | 阶段 1 + 新服务 | 需新建拉动服务，与 MES 集成（`FabricArrivalService` 是面料到货，非线边仓） |
| 在制状态库存 | 阶段 3 | 需先拆分 `StockType` 维度 |

---

## 4. 风险与约束

1. **不要为了通用而通用**：阶段 3 影响面最大且业务口径未定，**不应提前做**。
2. **能力集不要过度设计**：初期用代码映射表即可，等仓型稳定后再考虑落库配置。
3. **硬编码规则先确认口径**：`FulfillmentRouteService` 的时效/运费/税率是演示值，
   配置化前需业务确认，否则只是把魔法数字从代码搬到数据库。
4. **保持 ADR-007 自愈机制**：任何新增列都应进自愈列表，存量库才能自动补齐。
5. **回归基线**：WMS 当前全量 **333/333** 通过；每个阶段完成后须保持全绿。

---

## 5. 建议执行顺序

| 优先级 | 事项 | 风险 | 收益 |
| --- | --- | --- | --- |
| 1 | 阶段 0.1 `WarehouseTypes` 常量 + 校验 | 低 | 新增仓型不改逻辑 |
| 2 | 阶段 0.2 消除 `StockType` 硬编码 | 低 | 消除魔法字符串 |
| 3 | 阶段 0.3 履约规则配置化（需业务口径） | 低-中 | 决策可配置 |
| 4 | 阶段 1 能力集 | 中 | **通用性的关键一步** |
| 5 | 阶段 2 跨境字段外挂 | 中-高 | 核心单据干净 |
| 6 | 阶段 3 库存状态正交化（需业务确认） | 高 | 支撑多仓型状态扩展 |

**推荐先做 1-2（低风险、纯收敛），再做 4（能力集，通用性收益最大）。**
阶段 3 建议等前置仓/线边仓真实需求明确后再评估。

---

## 6. 实施进度

| 阶段 | 状态 | 提交 |
| --- | --- | --- |
| 0.1 `WarehouseTypes` 常量 + 校验 | ✅ 已完成 | `0cb0db9` |
| 0.2 消除 `StockType` 硬编码 | ✅ 已完成 | `0cb0db9` |
| 0.3 履约规则配置化 | ✅ 已完成（确认口径：演示值兜底 + 规则覆盖 + 维度统一） | 本次提交 |
| 1 仓类型→能力集 | ✅ 已完成（能力映射 + 补货能力驱动 + 能力目录端点） | 本次提交 |
| 2 跨境字段外挂 | ✅ 已完成（外挂表 + 双写 + 回填 + 全部读取点迁移；核心字段仅作回退保留） | 本次提交 |
| 3 库存状态正交化 | ✅ 口径已拍板；3.0 常量+映射、3.1 分账核心双写+回填+复核清单、3.2 读取点迁移、3.3 复合分账键切换、3.4 移除 StockType 核心（库存主表物理列从 EF 映射移除、双维度成唯一权威、EF 查询/写入/seeder/测试全链路迁移，451/451 绿）已落地；单据实体 StockType 快照列+常量类+前端表单列为阶段 3.5 后续专项，排期见 `WMS_STOCK_DIMENSION_DOCUMENTS_PLAN.md`；详见 `WMS_STOCK_DIMENSION_POLICY.md` | 本次提交 |

0.1/0.2 实测：新增 `WarehouseTypeTests` 17 例，WMS 全量 **350/350** 通过。

### 0.3 口径确认结果（已落地）

- **数值口径**：现有 25/12/40、5%/15%/8%/20%、2/7/12 是演示值 → 保留为 `FulfillmentDefaults` 代码兜底；业务真实口径后续通过规则表配置，不写死代码。
- **配置载体**：`WmsFulfillmentRule` 加三个可空覆盖字段 `LeadTimeDaysOverride` / `ShippingCostOverride` / `TaxRateOverride`（null 走兜底）；ADR-007 自愈列已注册，存量库自动补列。
- **维度统一**：三个指标统一为「仓型 × 目的国」。原时效按「仓库所在国 vs 目的国」，与其余两者维度不一致，0.3 起统一。
- 打分逻辑：`rule.Override ?? FulfillmentDefaults.XXX(仓型, 目的国)`；覆盖值为空时行为与兜底一致。
- 实测：新增 `FulfillmentDefaultsTests` + `FulfillmentOverrideTests` 共 16 例，WMS 全量 **366/366** 通过；前端 `vue-tsc` 通过。

### 阶段 1 落地说明（已落地）

- **能力集代码映射起步**：新增 `WarehouseCapabilities`（7 个文档能力 + `ReplenishmentTarget`），仓型→能力映射含规划中的 forward/line_side；`CapabilitiesOf`/`Has` 供流程门禁，未知仓型兜底 `[Batch]`。遵循约束 2，未落库、不过度设计。
- **补货目标仓能力驱动**：`ReplenishmentService.GenerateAsync` 从写死 `overseas → bonded` 改为按 `ReplenishmentTargetPriority()`（overseas → bonded → forward）推导；新增可补货仓型只需改能力映射一行，流程代码不再出现仓型链。显式指定目标仓仍最优先，现有种子行为不变。
- **边界判断**：跨境发货 `ShipAsync` 仍以「目的国字段」触发——这是**单据级**跨境标记（保税仓也发国内单），故意不改仓型能力门禁；能力集只用于「仓型决定仓库能力」的场景，避免误伤。
- **能力可见化**：新增 `GET /api/warehouse/capabilities` 暴露能力项/仓型映射/补货优先级，前端仓库列表加「能力集」列从该端点按仓型展示（单一真相源在后端，前端只做中文标签）。列设置 localStorage key 升 v2。
- 实测：新增 `WarehouseCapabilityTests` 10 例，WMS 全量 **376/376** 通过；前端 `vue-tsc` 通过。

### 阶段 2 落地说明（已完成阶段一，双写过渡期）

- **边界确认（用户拍板）**：8 个跨境字段被 8+ 服务 / 多 Controller 响应 / 种子 / 十几处测试直接读写，物理搬迁是大爆炸式改动。选择**建外挂表 + 双写 + 核心字段保留**，达成「数据有独立归属」目标且零破坏。彻底删字段留后续批次。
- **外挂实体**：新增 `WmsOutboundCustomsInfo`（OutboundId 既主键又外键，一对一），镜像 9 个跨境字段（含 CurrencyCode/ParcelCount）。
- **一处双写**：`WmsDbContext.SaveChanges(Async)` override 扫描 Added/Modified 的出库单，自动 upsert 外挂记录——覆盖所有写入路径（服务/种子/合拆单/未来新服务），不逐个改写入点。外键级联删除。
- **存量回填**：ADR-007 `EnsureSchema` 加外挂表 `CREATE TABLE IF NOT EXISTS`（新库靠 EnsureCreated）；`Seed` 末尾 `BackfillOutboundCustomsInfo` 用 `INSERT...SELECT...WHERE NOT EXISTS` 幂等回填，不覆盖已镜像数据。
- **统一读取入口**：`OutboundCustomsInfoService.GetAsync` 外挂优先、主表回退，供后续读取点逐点迁移；现有流程仍直读主表字段（零破坏）。
- 实测：新增 `OutboundCustomsInfoTests` 7 例（自动双写/更新镜像/外挂优先/缺失回退/幂等回填/种子全覆盖/端点），WMS 全量 **383/383** 通过。

**阶段 2 收尾（读取点迁移，已完成）**：
- 全部 6 处跨境字段读取点迁到 `OutboundCustomsInfoService`（外挂优先、回退主表）：`OutboundService`（申报校验/拆包/发货合规）、`TaxService`（税费估算）、`ShippingLabelService`（面单）、`BillingService`（出库计费）、`OutboundInterceptService`（合单批量读/拆单）、`OutboundController`（OMS 反查摘要）。
- `OutboundCustomsInfoService` 扩展 `GetForOrderAsync(order)`（已加载 order 省一次回退查询）与 `GetForOrdersAsync(orders)`（批量避免 N+1）；`FromOrder` 收敛为唯一回退实现。
- **写入点不动**：Pack/Create/Quote/合拆单写入仍走主表字段 + SaveChanges 镜像，双写机制保持不变。
- **验证手法**：raw SQL 制造主表/外挂表不一致，断言业务读取点取外挂表值（`TaxService` 读到外挂表目的国、`GetForOrderAsync` 优先外挂已加载主表）。新增 `OutboundCustomsReadMigrationTests` 3 例；WMS 全量 **386/386** 通过。
- **剩余（最后一步，低收益高风险，暂不做）**：删除主表 9 个跨境字段 + 前端契约切换。当前主表字段仅作双写镜像与回退源，读取已不依赖；但删除会触及实体/种子/自愈列/前端详情契约/测试断言，且需确保存量库回填完整，应独立排期。

---

## 7. 附：本次已完成的缺陷修复

`InventoryService.GetDetailsByProductAsync` 自行实现了一套头程在途逻辑并**硬编码 `"duty_paid"`**，
与 FIX-09 修好的 `CrossBorderStockService` 形成双口径——同一批头程在
PLM 商品详情页与跨境库存总览里会落到不同库存属性。

修复（commit `d3578e9`）：
- `StockTypes.NormalizeForHeadway` 提升为**唯一权威口径**（已声明且合法 → 归一化；空/非法 → unknown）。
  该方法此前已定义但**生产代码无人调用**，三处各写各的内联变体。
- `InventoryService` 改为读取头程单 `StockType`；`CrossBorderStockService` / `HeadwayService` 统一调用该方法。
- 新增 4 例测试（含"两视图必须同口径"断言）；WMS 全量 **333/333** 通过。
