# WMS 库存状态维度正交化 — 业务口径梳理（待拍板）

> 阶段 3 的前置产物。**本文不含实现代码**，只梳理现状、口径选项与决策点。
> 架构方案见 `WMS_GENERAL_WAREHOUSE_ARCHITECTURE.md` 阶段 3。
> 状态：✅ 口径已拍板（2026-12-13，4 个决策点见第 5 节），进入分阶段实现。

---

## 0. 结论先行

`StockType` 当前是**一个字段混装两个正交维度**：海关监管状态（完税/保税）与质量可用状态（待检/不良/退运）。
这不是纯理论问题，代码里已经出现三处实证冲突：

1. `QcService.TargetStockType("resalable")` 返回 `duty_paid` —— 质量可再售被迫借用海关监管值表达。
2. 一件「保税不良品」（bonded + defect）无法表示，`bonded` 与 `defect` 只能二选一。
3. `StockLedgerService` 以 `StockType` 单值作为分账键并断言「绝不跨属性合并」，拆维度意味着分账键 1→2，全链路受影响。

**核心判断**：这一步的难点不是加字段，而是**存量单值如何无损映射到双维度**，以及**分账键是否要扩成复合键**。
这两点必须业务拍板，否则会重蹈阶段 0.3「把魔法数字搬进数据库」的覆辙。

---

## 1. 现状盘点（代码实证）

### 1.1 `StockTypes` 取值与语义

来源：`Services/StockLedgerService.cs:6-33`

| 取值 | 常量 | 实际语义维度 | 说明 |
| --- | --- | --- | --- |
| `duty_paid` | `DutyPaid` | 海关监管 | 完税可售，也是 `Normalize()` 的默认兜底值 |
| `bonded` | `Bonded` | 海关监管 | 保税库存 |
| `inspect` | `Inspect` | 质量可用 | 待检（换标/维修质检分级目标） |
| `defect` | `Defect` | 质量可用 | 不良/报废 |
| `return` | `Return` | 质量可用 | 退货待质检 |
| `unknown` | `Unknown` | 占位 | FIX-09 头程在途未声明属性，**不在 `All` 白名单** |

### 1.2 承载实体（11 个）

| 实体 | 字段语义 | 注释实证 |
| --- | --- | --- |
| `WmsInventory` | 库存分账主维度 | `duty_paid / bonded / inspect / defect / return` |
| `WmsBondedLedger` | 台账记录的属性快照 | — |
| `WmsAsn` | ASN 预约到货属性 | CB-11 库存属性 |
| `WmsHeadwayShipment` | 头程在途属性（权威来源） | FIX-09 空/unknown 不误标完税 |
| `WmsTransfer` | 调拨目标属性 | 「调拨不得跨库存属性」 |
| `WmsInboundOrder` | 入库过账目标属性 | 「过账到哪一类库存」 |
| `WmsOutboundOrder` | 出库消耗属性 | 「只能消耗同类库存」 |
| `WmsStocktake` / `WmsStocktakeItem` | 盘点范围 | 「盘点只覆盖同一库存属性」 |
| `WmsSerialNumber` | 序列号库存属性 | — |
| `WmsReplenishmentSuggestion` | 补货建议属性 | — |

### 1.3 依赖 StockType 的服务（18 个）

按角色分类：

- **分账核心**：`StockLedgerService`（`FindAsync` 按属性定位、`AssertType` 跨属性拦截、`AdjustAsync` 写台账）
- **质量流转**：`QcService`（退货→分级→二次上架）、`RmaService`
- **海关监管**：`CustomsClearanceService`（FIX-05 放行时 bonded→duty_paid）、`AsnService`（FIX-06 清关门禁）
- **库存视图**：`InventoryService`、`CrossBorderStockService`（按 国家+仓+货主+StockType 分组汇总）、`CrossBorderDashboardService`
- **单据流转**：`InboundService`、`OutboundService`、`MovementService`、`StocktakeService`、`OutboundInterceptService`
- **其他**：`HeadwayService`、`ReplenishmentService`、`SerialLabelService`、`InventoryPushService`、`WarehouseTypes`

### 1.4 前端契约

`stock-ledger/types.ts:20`、`cross-border-stock/types.ts:15` 各有一份硬编码标签：
`duty_paid 完税 / bonded 保税 / inspect 待检 / defect 不良 / return 退运 / unknown 待确认`。
拆维度后这两处需同步改造。

### 1.5 测试锁定

约 30 个测试文件直接断言 `StockTypes.*` 或跨境/质量语义字符串，其中与本阶段强相关：
`StockLedgerTests`、`QcGradingTests`、`BondedClearanceConversionTests`、`AsnClearanceGateTests`、
`HeadwayStockTypeTests`、`CrossBorderStockTests`、`CrossBorderE2ETests`、`StockOperationTests` 等。

---

## 2. 正交化后的目标模型（候选）

架构方案建议的两个维度：

| 维度 | 字段名（候选） | 取值域 | 语义 |
| --- | --- | --- | --- |
| 质量/可用状态 | `StockStatus` | `available` / `inspect` / `defect` / `return` / `in_production` | 通用仓储语义，非跨境仓也有 |
| 海关监管状态 | `CustomsStatus` | `duty_paid` / `bonded` / `none` | 跨境语义，非跨境仓恒为 `none` |

正交表达能力示例：

| 业务场景 | StockStatus | CustomsStatus | 当前单值能否表示 |
| --- | --- | --- | --- |
| 完税可售 | available | duty_paid | ✅ duty_paid |
| 保税可售 | available | bonded | ✅ bonded |
| 保税不良品 | defect | bonded | ❌ 无法表示 |
| 完税待检 | inspect | duty_paid | ❌ 只能写 inspect，监管信息丢失 |
| 退货待质检 | return | ? | ⚠️ 当前 return 不携带监管信息 |
| 在制品（线边仓） | in_production | none | ❌ 无此值 |

---

## 3. 存量单值 → 双维度映射（关键难题）

这是本阶段**最需要业务判断**的部分。当前 5 个真实值里，只有 2 个明确属于监管维度，3 个属于质量维度且**不含监管信息**：

| 存量值 | → StockStatus | → CustomsStatus | 判断依据 / 疑点 |
| --- | --- | --- | --- |
| `duty_paid` | available | duty_paid | 明确 |
| `bonded` | available | bonded | 明确 |
| `inspect` | inspect | **？** | 待检品是完税还是保税？现有数据无此信息 |
| `defect` | defect | **？** | 不良品监管状态未知 |
| `return` | return | **？** | 退货来源可能是国内或跨境 |

三种可选口径：

- **A. 质量类存量统一 `CustomsStatus = none`**：简单、不臆造数据，但跨境仓里的待检/不良会丢失监管归属，可能导致保税台账对不上。
- **B. 按仓库的 `CustomsRegime` 推断**：保税仓的库存一律 `bonded`，否则 `duty_paid`/`none`。更贴近业务，但仓库监管模式变更多，历史快照未必准确。
- **C. 质量类存量按 `duty_paid` 兜底**：与当前 `Normalize()` 默认一致，兼容旧行为，但会把待检保税品错标为完税——FIX-09 刚修过同类问题，需谨慎。

---

## 4. 影响面与迁移策略

### 4.1 分账键决策（结构性影响）

`StockLedgerService.FindAsync` 现按 `WarehouseId + 商品 + StockType + LocationId` 定位库存记录。
拆维度后有三种键策略：

- **键策略 1：复合键** —— 分账键变为 `WarehouseId + 商品 + StockStatus + CustomsStatus + LocationId`。
  语义最正确，但要改动所有 `FindAsync` 调用、台账查询、盘点范围、调拨约束、ASN 过账目标。
- **键策略 2：仅 StockStatus 进键** —— `CustomsStatus` 降为库存记录的附加属性，不参与分账。
  改动最小，但同一商品同一质量状态在完税/保税间无法分账，等于没解决核心问题。
- **键策略 3：合成复合维度值（不拆字段）** —— 保持单字段，取值改为 `bonded:available` 这类复合串。
  零结构改动，但语义没真正正交，只是换了个编码方式，属于换汤不换药。

### 4.2 迁移策略（参考阶段 2 成功经验）

阶段 2 用「外挂表 + SaveChanges 双写 + 存量回填 + 读取点逐点迁移」做到了零破坏，本阶段可复用同一模式：

1. 新增 `StockStatus` / `CustomsStatus` 两列（ADR-007 自愈），`StockType` 保留为兼容列；
2. SaveChanges 时由 `StockType` 自动派生两列（或反过来，取决于哪边是权威）；
3. 存量按第 3 节选定口径回填；
4. 分账/查询/展示逐点迁到双维度；
5. 全部迁移稳定后，再移除 `StockType`。

但本阶段比阶段 2 多一层风险：**阶段 2 是 1:1 字段镜像，本阶段是 1:2 且有信息损失（质量类存量无监管信息）**，不可逆性更高。

---

## 5. 待拍板的决策点

| # | 决策点 | 拍板结果 |
| --- | --- | --- |
| D1 | 是否现在启动阶段 3 实现？ | ✅ **定口径后分阶段实现**——按阶段 2 双写过渡模式落地 |
| D2 | 维度命名与取值域 | ✅ **`StockStatus`+`CustomsStatus`，本期即纳入 `in_production`**（线边仓在制状态提前纳入） |
| D3 | 质量类存量的 `CustomsStatus` 映射 | ✅ **按仓库 `CustomsRegime` 推断**（保税仓→bonded，其余→none），需产出人工复核清单 |
| D4 | 分账键策略 | ✅ **复合键（StockStatus+CustomsStatus）**——仓库+商品+两维度+库位 |

### 5.1 拍板后的执行契约

- **维度取值域（最终）**：
  - `StockStatus`：`available` / `inspect` / `defect` / `return` / `in_production`
  - `CustomsStatus`：`duty_paid` / `bonded` / `none`
- **分账键（最终）**：`WarehouseId + 商品 + StockStatus + CustomsStatus + LocationId`（复合键）
- **存量映射规则（最终）**：
  - `duty_paid` → (available, duty_paid)；`bonded` → (available, bonded)
  - `inspect` → (inspect, 按仓库 CustomsRegime 推断)；`defect` → (defect, 推断)；`return` → (return, 推断)
  - 推断口径：仓库 `CustomsRegime` 为保税类 → `bonded`，否则 → `none`
  - **必须产出人工复核清单**：所有被推断为 bonded 的存量库存记录，供业务核对
- **迁移方式**：复用阶段 2 的 strangler 模式——加列（ADR-007 自愈）→ 双写/派生 → 存量回填 → 读取点逐点迁移 → 分账键切换 → 最终移除 `StockType`。

### 5.2 实现阶段拆分建议（供后续排期）

| 阶段 | 内容 | 风险 |
| --- | --- | --- |
| 3.0 | 常量类 `StockStatuses` / `CustomsStatuses` + 映射函数 `StockDimensionMapper`（单值↔双维度）+ 单元测试 | 低 |
| 3.1 | 实体加两列 + ADR-007 自愈 + SaveChanges 从 `StockType` 派生双维度（双写）+ 存量回填 + 复核清单 | 中 |
| 3.2 | 读取点逐点迁到双维度（库存视图/台账/前端标签），保持 `StockType` 写入兼容 | 中 |
| 3.3 | 分账键切换到复合键（`StockLedgerService.FindAsync`/台账/盘点/调拨/ASN），双维度成为权威 | 高 |
| 3.4 | 移除 `StockType` 字段 + 前端契约切换 | 高 |

> 3.3 是全局最高风险点，须在 3.0-3.2 全部稳定、复核清单确认后单独排期。

---

## 6. 为什么这一步此前被标注「不提前做」

架构方案原文：现有 `StockType` 是单值字段，拆维度意味着库存分账键从 1 个变 2 个——
`StockLedgerService` 的「按属性定位库存、绝不跨属性合并」逻辑、盘点范围、调拨约束、ASN 过账目标全部受影响。
且前置仓/线边仓的真实状态需求尚未明确（`in_production` 等取值是否必要仍待定）。
因此必须用业务口径先行，避免把技术重构做成无依据的猜测。

---

## 7. 实现进度

| 阶段 | 状态 | 落地内容 |
| --- | --- | --- |
| 3.0 常量+映射 | ✅ 已完成 | `Services/StockDimensions.cs`：`StockStatuses`/`CustomsStatuses`（含 `in_production`/`none`/保税监管白名单）、`IStockTyped` 契约、`StockDimensionMapper` 双向映射（单值↔双维度，D3 regime 推断）。40 例单测。 |
| 3.1 加列+双写+回填 | ✅ 已完成（分账核心） | `WmsInventory` 加 `StockStatus`/`CustomsStatus` + ADR-007 自愈列；`WmsDbContext.SaveChanges` 集中派生（仅新增或 `StockType` 变更时触发，保护 D3 回填值）；`WmsDbSeeder.BackfillStockDimensions` 按仓库 `CustomsRegime` 推断回填（幂等）；`GET /api/inventory/stock-dimension-review` 人工复核清单。9 例测试。 |
| 3.2 读取点迁移 | ✅ 已完成 | 统一读取口径 `StockDimensionReader`（双维度列均回填才采用、否则整对回退 StockType）；库存列表/低库存/跨境总览/商品详情/台账输出双维度；新增 stockStatus/customsStatus 筛选（旧 stockType 兼容）；前端三页标签双维度化。8 例迁移测试。 |
| 3.3 分账键切换 | ✅ 已完成 | `StockLedgerService.FindAsync` 切到复合键（双维度列精确匹配 + 未回填行回退 StockType），调用方仍传单值零改动；新增 `FindByDimensionsAsync` 精确入口（清关放行已迁）；派生按仓库 regime + pinned 保护显式维度；台账查询支持双维度筛选。8 例迁移测试。 |
| 3.4 移除 StockType | ✅ 已完成（核心） | 库存主表 `StockType` 物理列从 EF 映射移除，降级为双维度计算视图；双维度成唯一权威；EF 查询/写入/seeder/测试全链路迁移；451/451 绿。单据实体快照列+常量类+前端表单保留为后续专项，排期见 `WMS_STOCK_DIMENSION_DOCUMENTS_PLAN.md`。 |

> 范围说明：3.1 只对分账核心 `WmsInventory` 加列实现双写；其余 10 个承载 `StockType` 的单据实体
> （ASN/调拨/入出库/盘点/序列号/补货建议等）的 `StockType` 是属性快照而非分账键，
> 在 3.2/3.3 逐点铺开时按需要实现 `IStockTyped`。这样把 3.1 的风险面压到最低。

实测：3.0 + 3.1 共新增 49 例；3.2 起累计至 **451/451** 通过（详见各阶段落地说明）。

### 3.2 落地说明（读取点迁移，已完成）

沿用阶段 2「外挂表 strangler」的双写过渡经验，但双维度列就落在 `WmsInventory` 主表上（3.1 已加），故 3.2 是**读取口径切换**而非外挂表切换：

- **统一读取口径**：新增 `StockDimensionReader.Read`。规则——`StockStatus`/`CustomsStatus` **两列都有效（非空且在取值域）才采用双维度列；任一列缺失则整对回退** `StockDimensionMapper.FromStockType(StockType)`。避免未回填存量行出现「一半新维度 + 一半兜底值」的半迁移状态；也已回填的 D3 bonded 质量类库存以双维度为准（单值 StockType 无法表达保税不良品）。
- **后端读取点**（均输出 `StockStatus`/`CustomsStatus`，保留 `StockType` 兼容字段）：库存列表 `GetListAsync`、低库存 `GetLowStockAsync`、跨境总览 `CrossBorderStockService.GetRowsAsync`、商品详情 `ProductStockDetail`、库存台账（`WmsBondedLedger` 加 `[NotMapped]` 计算属性，按 `StockType + CustomsRegime` 派生，符合 D3 口径）。在途补行（头程/调拨）无双维度列，按单值派生。
- **筛选**：新增可选 `stockStatus`/`customsStatus` 查询参数（列表 + 跨境视图），旧 `stockType` 筛选行为完全不变；`MatchesLegacyFilter` 用回推单值保证过渡期语义一致。
- **未触碰（按计划留待后续）**：分账键（`StockLedgerService.FindAsync`）、按 StockType 的分组粒度、写入路径、`StockType` 字段本身——分别属 3.3/3.4 范围。`WmsBondedLedger` 等单据实体未加双维度列（快照属性，非分账键）。
- **前端**：库存/跨境库存/库存流水三页的「库存属性」列改为展示「质量 · 监管」双维度（如「不良 · 保税」），缺字段旧数据回退单值标签；列表/跨境页加质量状态、监管状态两个筛选下拉；types 增加双维度字段与标签常量，`stockType` 保留兼容。
- **迁移验证**：新增 `StockDimensionReadMigrationTests` 8 例——raw SQL 制造 `(StockType=defect)` 与 `(StockStatus=inspect, CustomsStatus=bonded)` 不一致，断言列表/低库存/跨境/详情四个读取点取双维度列；覆盖未回填整对回退、新维度筛选与旧筛选并存、台账按监管方式派生、兼容筛选匹配。
- 实测：新增 8 例，WMS 全量 **443/443** 通过；前端 `vue-tsc` 通过。

### 3.3 落地说明（复合分账键，已完成）

沿用 strangler 兼容模式：**分账定位键切换，但调用方与写入契约零破坏**。

- **FindAsync 切复合键**：定位条件从 `WarehouseId + 商品 + StockType + LocationId` 改为 `WarehouseId + 商品 + (StockStatus, CustomsStatus) + LocationId`。10 处调用方仍传单值 `StockType`，服务内部按仓库 `CustomsRegime` 用 D3 口径派生期望双维度（与 3.1 回填同源，避免保税仓新建质量类库存派生为 none、与回填 bonded 分裂成两条账）。**未回填存量行**（双维度列空）回退按 `StockType` 命中，过渡期不漏账。
- **精确复合键入口**：新增 `FindByDimensionsAsync(stockStatus, customsStatus)`，可表达单值无法无损表达的组合（`(inspect, duty_paid)`、`in_production` 等）。清关放行 `bonded→duty_paid` 已迁到此入口，显式声明监管维度。
- **派生权威源处理**：`DeriveStockDimensions` 改为按仓库 regime 派生；新增行由精确入口写入的显式双维度用 `[NotMapped] StockDimensionsPinned` 标记保护，不被 SaveChanges 从 `StockType` 重派生覆盖（`in_production` 等无单值对应的组合必须如此）。**保留 3.1 契约**：`StockType` 变更仍重派生、非 `StockType` 变更不覆盖回填值。
- **AdjustAsync / AssertType**：均改以统一双维度口径校验与拦截，兼容 `in_production` 等新取值。
- **台账查询**：`QueryAsync` 增加可选 `stockStatus`/`customsStatus` 筛选（`[NotMapped]` 派生列无法下推 SQL，故内存过滤后 take；旧 `stockType` 筛选不变）。台账保持 3.2 的 `[NotMapped]` 派生而非加真实列——它是 append-only 流水快照、不参与库存定位，加真实列会牵动 seed 8 处并破坏 3.2 测试假设，收益不抵风险。
- **未触碰（留待 3.4）**：`StockType` 字段本身、单据实体的属性快照、前端契约——3.4 统一移除。
- **迁移验证**：新增 `StockDimensionKeyMigrationTests` 8 例——同仓不同单值分账、`(inspect,duty_paid)` 与 `(inspect,bonded)` 精确分离、`in_production` 不被派生覆盖、未回填回退、D3 regime 派生一致性、`AssertType` 双维度比较、`AdjustAsync` 接受新维度、台账双维度筛选。
- 实测：新增 8 例，WMS 全量 **451/451** 通过。本阶段无前端改动（仅加可选查询参数，契约兼容）。

### 3.4 落地说明（移除 StockType 核心，已完成）

沿用 strangler 兼容模式：**物理列从 EF 映射移除，双维度成为唯一权威，调用方与 DTO 契约保持兼容**。

- **库存主表去 StockType**：`WmsInventory.StockType` 从物理列降级为 `[NotMapped]` 双向计算属性——getter 用 `ToCompatStockType`（`available+none → unknown` 保证 FIX-09 无损往返），setter 从单值派生双维度（兼容仍写单值的历史调用方）。EF 不再映射该属性（分账索引同步改双维度），EnsureCreated 新库不再建列；存量库物理列由 ADR-007 保留、EF 不读，兼容回滚。
- **派生链收敛**：`DeriveStockDimensions` 不再从 `StockType` 派生（属性已不映射、`IsModified` 失效），职责缩减为对新增的质量类库存按仓库 `CustomsRegime` 修正监管维度（D3，与回填同源）；`FindCoreAsync` 删除未回填行的单值回退分支，双维度是唯一定位依据；新建行不再写 `StockType`（避免经 setter 反向覆盖 `in_production` 等无单值组合）。
- **EF 查询全链路迁移**：所有针对 `WmsInventory` 的 LINQ 查询从 `x.StockType` 改为双维度——库存列表、跨境总览（分组键改双维度）、推送、移库、出库预检、盘点、分账台账查询、seeder 判重（6 处）。旧 `stockType` 筛选保留兼容：质量类单值只约束 `StockStatus`（监管维度由仓库决定，不强推 none 以免漏保税质量类库存），监管类约束 `(available, 对应监管)`。新增 `StockDimensionMapper.MatchesLegacyCode`/`NormalizeHeadway`/`ToCompatStockType` 作为双维度侧 API。
- **种子幂等**：seeder 判重派生必须带仓库 regime（与 SaveChanges 派生链同源），否则保税仓质量类判重为 none、写入后被修正为 bonded，重复 Seed 会误插入——已修正并验证幂等。
- **测试迁移**：7 个测试文件的 EF 查询从 `StockType == "..."` 迁到双维度；6 个 3.x 过渡期测试更新为 3.4 语义（StockType 是双维度回推视图、不再有单值/双维度不一致）；回退测试改为验证按双维度精确定位。
- **未纳入本轮（后续专项，用户已确认）**：①9 个单据实体（ASN/头程/调拨/入出库/盘点/序列号/补货建议）的 `StockType` 是业务快照非分账键，删列需逐个补双维度列并重设 FIX-09 头程权威口径，收益低风险高；②`StockTypes` 常量类承载 `NormalizeForHeadway` 语义、被 200+ 测试引用，物理删除列为独立专项；③前端单据写入表单（ASN/头程/盘点）需在单据上声明库存属性，随单据实体列一并迁移。上述三项的完整排期（含 A/B/C 三分法口径、阶段拆解与验收标准）见 `WMS_STOCK_DIMENSION_DOCUMENTS_PLAN.md`。
- **实测**：WMS 全量 **451/451** 通过；前端本轮零改动，`vue-tsc` 通过（EXIT=0）。
