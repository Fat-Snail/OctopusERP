# 物料齐套与排产查询设计（Kitting & Scheduling）

> 适用范围：OMS 订单详情「物料齐套与排产」、CRM 销售工作台订单履约卡片、WMS 齐套检查/生产领料门禁。
> 定位：**只读**的齐套校验与排产时间轴查询，不建 MRP 表、不自动下推采购/工单、不落中间表。
> 前置规划见 `docs/plans/SALES_WORKBENCH_PLAN.md` 4.2 / 4.3 / 7.1 / 7.2。

---

## 1. 总体链路

```
                 ┌───────────────────────── MES (:5006) ─────────────────────────┐
                 │ KittingBomQueryService      → GET /api/internal/kitting-bom   │
                 │ ProductionScheduleQueryService → GET /api/internal/production-schedule │
                 └───────────────▲───────────────────────────────▲───────────────┘
                                 │ 取 BOM（兜底）                 │ 取排产时间轴
┌──────────── WMS (:5005) ───────┴────────┐              ┌───────┴──── OMS (:5009) ──────────┐
│ KittingService                        │              │ FulfillmentEnrichmentService      │
│  ├ 演示档案 DemoCompanyProfile（优先）  │◄─────────────┤  ├ 调 WMS /api/internal/kitting    │
│  └ IBomSource → MesBomSource（兜底）    │  齐套结果     │  └ 调 MES /api/internal/production-schedule │
│ GET /api/internal/kitting             │              │ GET /api/order/{id}/fulfillment-detail │
│ GET /api/kitting/check（登录态）        │              └───────────────────────────────────┘
│ ProductionPickingService 领料门禁       │                          ▲
└───────────────────────────────────────┘                          │ 复用同一组内部接口
                                                        ┌──────────┴──── CRM (:5004) ──────┐
                                                        │ SalesWorkbenchService 履约卡片    │
                                                        └──────────────────────────────────┘
```

所有跨系统内部接口统一使用 `X-Internal-Secret: {InternalApi:SharedSecret}`（`InternalApiSecret.Resolve`），
超时 3 秒，任何失败都**降级**而非抛错：齐套/排产返回 `Ok=false`，不影响订单其余字段。

---

## 2. 物料齐套（WMS）

实现：`OctopusWMS/src/OctopusWMS.Api/Services/KittingService.cs`

### 2.1 计算流程

按「订单行 SKU × 数量」实时计算，不落表：

1. **取 BOM**（优先级从高到低）
   1. 演示档案 `DemoCompanyProfile.Manufacturing` 命中 SKU 且有明细行（三款演示成品，含损耗率）；
   2. 注入的 `IBomSource` 兜底：`MesBomSource` 调 MES `GET /api/internal/kitting-bom?skuCode=`，
      覆盖独立站导入商品等不在演示档案里的 SKU；
   3. 都没有 → 无 BOM 结果：`HasBom=false, Complete=false, TotalLines=0, Rate=0`。
2. **卷积毛需求**
   `required = round(组件用量 × (1 + 损耗率) × 订单数量, 2)`。
3. **查可用库存**
   一次查出全部物料相关库存行，按物料编码聚合「可用量」：
   - 仅计入 `StockStatus = available`（质量可用）且 `CustomsStatus != bonded`（非保税）的库存；
     待检/不良/退货/在制/保税一律不计。普通仓 `CustomsStatus = none` 视为可用。
   - 单行可用量 = `max(0, Quantity - LockedQuantity)`，多仓/多行求和。
   - 物料编码解析 `ResolveCode`：优先 `WmsInventory.ProductCode`；存量库未回填时取
     `Spec` 第一段（`" · "` 之前）兜底。
4. **逐项判定**
   - `shortage = max(0, round(required - available, 2))`
   - `satisfied = shortage <= 0`
   - 物料名称优先取 BOM 行名称，其次 `DemoCompanyProfile.Materials`，最后回落编码；单位优先演示档案物料表，其次库存行单位。

### 2.2 齐套口径

| 字段 | 规则 |
|---|---|
| `kittingRateRule` | 固定 `satisfied_lines/total_lines`（项数口径，简单可解释） |
| `totalLines` / `satisfiedLines` | BOM 组件行数 / 其中满足项数 |
| `rate` | `satisfiedLines / totalLines`（4 位小数），无 BOM 为 0 |
| `complete` | `totalLines > 0 && satisfiedLines == totalLines`；**无 BOM 恒为 false** |
| `hasBom` | 是否取到非空 BOM；无 BOM 时 false |
| `shortages` | `lines` 中 `shortage > 0` 的项，供工作台/履约卡片展示 |

> **关键约束：无 BOM ≠ 齐套。** 早期版本无 BOM 时返回 `totalLines=0, complete=true`，导致前端出现
> 「齐套率 0%（0/0 项）」却显示「全部齐套」；现在无 BOM 一律 `HasBom=false / Complete=false / TotalLines=0`，
> 由下游显式展示「未定义 BOM」。

### 2.3 领料门禁

`ProductionPickingService` 释放领料前调用 `KittingService.ComputeAsync(wo.SkuCode, plannedQty)`：

- `HasBom = false` → 拒绝，提示「该 SKU 未定义 BOM，无法进行齐套校验」；
- `Complete = false` → 拒绝，返回缺料明细；
- 仅全部满足时允许配料。

### 2.4 接口

| 接口 | 鉴权 | 说明 |
|---|---|---|
| `GET /api/internal/kitting?skuCode=&quantity=` | `X-Internal-Secret` | 供 OMS / CRM 调用，返回 `KittingResult` |
| `GET /api/kitting/check?skuCode=&quantity=` | JWT | 库存页「齐套检查」入口，同一 `KittingService` |
| `GET /api/production-picking/kitting-board?warehouseId=` | JWT | 生产齐套看板（工单维度的齐套行） |

---

## 3. BOM 反查（MES `KittingBomQueryService`）

实现：`OctopusMES/src/OctopusMES.Api/Services/KittingBomQueryService.cs`
接口：`GET /api/internal/kitting-bom?skuCode=`（`X-Internal-Secret`）

`ResolveCandidateProductIdsAsync(sku)` 解析 SKU 对应的 MES 产品 Id 集合：

1. `DemoCompanyProfile.ProductIdFor(sku)` 命中 → **只返回该演示产品 Id**（权威，避免误命中库里同编码的旧产品）；
2. 否则回退数据库：
   - `mes_product.ProductCode = sku` 直接命中；
   - 作为组件命中 `mes_bom_item.MaterialCode = sku`，反查所属 `mes_bom.ProductId`
     （独立站导入商品：每个 SPU 的 BOM 由其 SKU 组成，因此组件反查可命中 SPU 的 BOM）。

`QueryAsync(sku)` 在候选产品中取 `Status = active` 的 BOM（`ProductId` 升序、`BomId` 降序取第一条），
按 `LineNo` 输出明细行；无 BOM / 空明细 / 空 SKU 一律返回 `Found=false`（不是错误）。

排产查询与齐套 BOM 查询**共用** `ResolveCandidateProductIdsAsync`，保证「能查到 BOM 的 SKU 也能查到工单」。

---

## 4. 排产时间轴（MES）

实现：`OctopusMES/src/OctopusMES.Api/Services/ProductionScheduleQueryService.cs`
接口：`GET /api/internal/production-schedule?skuCode=`（`X-Internal-Secret`）

> 系统没有独立 MRP 运算；这里回答的是「已排产工单的计划开工 / 完工日」，不是 MRP 结果。

### 4.1 工单匹配

```csharp
var productIds = await bomQuery.ResolveCandidateProductIdsAsync(sku);  // 演示档案 + DB 反查
var prefix = sku + " ·";
// PlmProductId ∈ productIds 或 Spec 以 "SKU ·" 开头（存量/人工工单兜底）
```

### 4.2 聚合口径

| 字段 | 规则 |
|---|---|
| `earliestStart` | 所有匹配工单 `PlannedStart` 的最小值（无排产时间为 `null`） |
| `latestEnd` | 所有匹配工单 `PlannedEnd` 的最大值 |
| `hasSchedule` | `earliestStart.HasValue`；无匹配工单或工单都没有计划开工时间 → 未排产 |
| `workOrderCount` | 匹配到的工单数（含未填计划时间的） |
| `timelineStatus` | 仅统计有 `PlannedStart` 的工单：全部 `completed` → `completed`；任一 `in_progress` 或 `ActualStart` 有值而 `ActualEnd` 为空 → `in_progress`；否则 `scheduled`；无排产工单 → `null` |

### 4.3 排产权威字段

`MesWorkOrder.PlannedStart / PlannedEnd / ActualStart / ActualEnd / Status`；本服务只读，不改排产、不下推任何单据。

---

## 5. OMS 履约聚合（`FulfillmentEnrichmentService`）

实现：`OctopusOMS/src/OctopusOMS.Api/Services/FulfillmentEnrichmentService.cs`
接口：`GET /api/order/{id}/fulfillment-detail`（沿用订单数据范围：业务员仅本人订单）
前端：`OctopusOMS/web/OctopusOMS.Web/src/views/OrdersView.vue`

### 5.1 聚合流程

1. 取订单非赠品行（`!IsGift`）；
2. 每行**并行**调用 `GET WMS /api/internal/kitting?skuCode&quantity` 与 `GET MES /api/internal/production-schedule?skuCode`；
3. 上游失败/超时/未配置地址/密钥缺失 → `KittingBrief.Ok=false` 或 `ScheduleBrief.Ok=false`（降级，不抛错）；
4. 计算 `OverallView`。

### 5.2 Order Overall 计算

| 字段 | 规则 |
|---|---|
| `allComplete` | 至少有一行齐套可用，且**所有**可用行满足 `Complete && TotalLines > 0`（无 BOM 不算齐套） |
| `anyShortage` | 任一可用行 `Shortages.Count > 0` |
| `noBomCount` | 可用行中 `TotalLines == 0` 的行数 |
| `degradedCount` | 齐套或排产任一不可用的行数 |
| `earliestStart` | 排产可用行的 `EarliestStart` 最小值 |
| `latestEnd` | 排产可用行的 `LatestEnd` 最大值 |

### 5.3 前端展示规则

| 条件 | 总状态文案 | 颜色 |
|---|---|---|
| `allComplete` | 全部齐套 | `text-success` |
| `anyShortage` | 存在缺料 | `text-destructive` |
| `noBomCount > 0` 且全部可用行都无 BOM | 未定义 BOM | `text-muted-foreground` |
| `noBomCount > 0` 且部分行无 BOM | 部分未定义 BOM | `text-muted-foreground` |
| `degradedCount > 0` | 部分系统数据不可用 | `text-warning` |
| 其他 | 待确认 | `text-muted-foreground` |

订单行级：

- 齐套：`kitting.ok` 为假 →「不可用」；`totalLines === 0` →「未定义 BOM」；否则显示 `rate%（satisfiedLines/totalLines 项）`，`complete` 绿否则红。
- 排产：`schedule.ok && hasSchedule` → 显示状态（`completed` 已完工 / `in_progress` 生产中 / `scheduled` 已排产）与日期区间
  `earliestStart → latestEnd`（`latestEnd` 为空时不出箭头）；否则「未排产」（`ok` 为假时显示「不可用」）。

---

## 6. CRM 销售工作台

实现：`OctopusCRM/src/OctopusCRM.Api/Services/SalesWorkbenchService.cs`

- 复用同一组内部接口（`/api/internal/kitting`、`/api/internal/production-schedule`），每个订单取首行的齐套/排产结果；
- 订单履约五步的「物料齐套」阶段文案：

| 条件 | 阶段状态 | 文案 |
|---|---|---|
| `Ok=false` | warn | `WMS 上游不可用` |
| `Ok=true && TotalLines=0` | pending | `未定义 BOM（无 BOM 明细）` |
| `Complete=true` | done | `齐套 satisfied/total 项（rate%）` |
| `Complete=false` | error | `缺料：满足 satisfied/total 项（rate%）` |

- 异常（Anomalies）判定顺序：
  1. `kitting_down`（warn，WMS 不可用）；
  2. `no_bom`（warn，`该 SKU 未定义 BOM，无法校验物料齐套`，跳转 WMS 库存页）；
  3. `shortage`（error，缺料明细）；
  4. `schedule_down`（warn）/ 未排产提示。
- 看板汇总 `KitCompleteCount` 仅统计「所有行齐套可用、`Complete` 且 `TotalLines > 0`」的订单；无 BOM 不计入。

---

## 7. 典型场景与判定结果

| 场景 | WMS 齐套 | MES 排产 | OMS 展示 |
|---|---|---|---|
| 演示成品（如 SP-TL-604-1BAT）库存充足 | 取自演示档案 BOM，100%，全部满足 | 演示产品 Id 命中工单，有排产 | 全部齐套 + 计划开工/完工 |
| 独立站导入商品，MES 有该 SPU 的 active BOM 与工单 | 演示档案未命中 → MES BOM 反查 → 正常卷积 | 组件反查产品 Id 命中工单 | 正常齐套率 + 排产区间 |
| 导入商品，MES 无 BOM 且无工单（如历史老商品） | `HasBom=false`，`totalLines=0` | `hasSchedule=false` | 「未定义 BOM」/「部分未定义 BOM」+「未排产」 |
| 商品有 BOM 但库存不足 | `Complete=false`，返回缺料清单 | 正常 | 「存在缺料」+ 齐套率 + 缺料明细 |
| WMS 不可达/超时 | `Ok=false` | 正常 | 「部分系统数据不可用」，齐套显示「不可用」 |
| MES 不可达/超时 | 正常 | `Ok=false` | 「部分系统数据不可用」，排产显示「不可用」 |

---

## 8. 测试与验证

| 模块 | 测试文件 | 覆盖点 |
|---|---|---|
| WMS | `OctopusWMS/tests/OctopusWMS.Api.Tests/KittingServiceTests.cs` | 演示成品全齐套、缺料、锁库/状态过滤、存量编码兜底、无 BOM `HasBom=false && Complete=false`、导入 SKU 通过 `IBomSource` 命中 |
| MES | `OctopusMES/tests/OctopusMES.Api.Tests/KittingBomQueryServiceTests.cs` | 产品编码直查、BOM 组件反查（导入商品）、无 BOM `Found=false` |
| MES | `OctopusMES/tests/OctopusMES.Api.Tests/ProductionScheduleQueryServiceTests.cs` | 演示编码 / 导入 SKU 反查工单、时间轴聚合、状态判定 |
| OMS | `OctopusOMS/tests/OctopusOMS.Api.Tests/FulfillmentEnrichmentServiceTests.cs` | 无 BOM 不判全部齐套、`NoBomCount`、降级计数与汇总 |
| CRM | `OctopusCRM/tests/OctopusCRM.Api.Tests/SalesWorkbenchTests.cs` | 无 BOM 告警 `no_bom`、阶段文案、看板计数排除无 BOM |

本地手工验证：

```bash
# WMS 齐套（内部接口）
curl -s "http://localhost:5005/api/internal/kitting?skuCode=SP-TL-604-1BAT&quantity=1" \
  -H "X-Internal-Secret: ${INTERNAL_SECRET}"

# MES BOM 反查
curl -s "http://localhost:5006/api/internal/kitting-bom?skuCode=SP-CH-512-65W-BLK" \
  -H "X-Internal-Secret: ${INTERNAL_SECRET}"

# MES 排产
curl -s "http://localhost:5006/api/internal/production-schedule?skuCode=SP-TL-604-1BAT" \
  -H "X-Internal-Secret: ${INTERNAL_SECRET}"

# OMS 履约详情（需登录 JWT）
curl -s "http://localhost:5009/api/order/{orderId}/fulfillment-detail" -H "Authorization: Bearer ${TOKEN}"
```

---

## 9. 设计约束与已知局限

1. **只读**：齐套实时计算、0 张新表；排产只读 MES 工单，不建 MRP、不自动下推采购/生产。
2. **入口 SKU 必须来自已鉴权订单行**：WMS/MES 内部接口按 SKU 单点查，不暴露全量数据；数据权限在 OMS 订单范围与 CRM 工作台入口控制。
3. **BOM 双源**：演示档案是硬编码演示数据，数据库 BOM 是导入商品的真实来源；演示档案命中时优先（避免同编码旧产品误命中），未命中才走 MES 反查。
4. **无 BOM 不等于齐套**：任何聚合层判断「全部齐套」都必须同时要求 `TotalLines > 0`。
5. **历史数据缺口**：依赖 PLM 制造版本 → MES 同步链路为商品生成 BOM 与工单；未生成的老商品会显示「未定义 BOM / 未排产」，需在 PLM 补 BOM/制造版本并发布同步，再在 MES 建生产订单排产（小米 14、iPhone 15 Pro 已按此流程补齐）。
6. **齐套只按项数**：不按金额/数量加权，也不考虑在途采购、替代料、预留占用。
7. **可用库存口径**：未扣安全库存、未考虑批次/效期；质量可用 + 非保税是唯一过滤条件。
