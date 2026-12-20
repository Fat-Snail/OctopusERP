# 易尤销售工作台规划（李四业务员视角）

> **文档性质**：跨模块架构规划与开发规格（不是需求追踪；需求追踪见 [REQUIREMENTS_YIYOU_SIMULATION.md](../requirements/REQUIREMENTS_YIYOU_SIMULATION.md)，FIN 模块细节见 [FIN_SYSTEM_PLAN.md](./FIN_SYSTEM_PLAN.md)）。
> **创建日期**：2026-12-17
> **触发来源**：用户以李四（业务员）视角提出三项日常工作诉求——① 登录就看到哪些客户该主动询问缺货/下单；② 订单履约状态（WMS 物料齐套、MRP 何时排产）；③ 货款动向（定金/已结单、本月/季/半年/上年成交量）。
> **本轮决策**：① 落地形态 = **统一销售工作台**（聚合层一屏看全，不分散到各系统）；② 齐套/MRP 深度 = **只读齐套 + 缺料清单 + 排产时间轴**（不建 MRP 表、不自动下推采购/工单）。
> **工作量口径**：S（半天～1 天）/ M（2～5 天）/ L（1～2 周）/ XL（独立排期）。

---

## 1. 需求背景：李四的三件事

用户原话（归纳）：

1. **补货提醒**：登录后看到有无商家需要下定——"福州天成超市每月 23 日前需主动询问缺货"，其他客户也会需要某一天提醒询问缺货。
2. **订单履约**：订单的履约状态——WMS 物料齐套情况、MRP 什么时候排产。
3. **货款动向**：有多少定金、多少已结单；本月、本季度、半年、上年的成交量。

这三件事**分属 5 个系统**：CRM（客户/提醒/合同）、OMS（订单）、WMS（库存/齐套）、MES（排产/BOM）、FIN（货款/BI）。因此这不是单点功能，而是跨系统聚合 + 数据权限一致性问题。

---

## 2. 现状盘点：已有能力 vs 缺口

### 2.1 补货提醒 —— 已有约 70%

**已具备**（无需重建）：

| 能力 | 实现 | 说明 |
|---|---|---|
| 提醒实体 | `CrmFollowUpReminder` | 字段齐备：`CustomerId` / `SkuCode` / `DayOfMonth` / `Action` / `AssignedTo` / `Status` / `LastDoneMonth` |
| 种子数据 | `CrmDbSeeder` | 已播种 2 条"每月 23 日主动询问缺货并确认下月订货量"（李百诚两款 SKU） |
| 查询接口 | `FollowUpReminderController` | 列表 + 标记完成（按 `LastDoneMonth` 防同月重复） |
| 前端页 | CRM 跟进提醒页 | 可查看与标记完成 |

**三个缺口**：

| 缺口 | 要改什么 |
|---|---|
| 其他客户也能配提醒 | 控制器只有列表 + 标记完成，需补 **POST 新增 / PUT 编辑 / DELETE 停用** 三个端点 |
| 不知道哪条到期/逾期 | `DayOfMonth` + `LastDoneMonth` 有数据但**无到期计算**，需新增 `FollowUpReminderService`：本月到期日、是否逾期、本月是否已完成 |
| 登录看不到 | 现在要进 CRM 跟进页才看得到，工作台首页需加"本月待办"卡片 |

**改动量**：3 个后端文件 + 1 个前端组件 + 契约补几条其他客户的提醒。**不需要新表**。

### 2.2 订单履约 —— 核心能力从零建（本方案最重）

现状是**散在三个系统、互不相通**：

| 系统 | 已具备 | 缺口 |
|---|---|---|
| OMS | 订单状态、出库单号、物流单号回写；履约聚合接口 `GET /api/order/{id}/fulfillment` 只返回"出库单 + 物流单号" | 无齐套结果、无排产时间，无法回答"什么时候能齐套/开工" |
| MES | 工序级排产 `MesSchedulePlan` / `MesScheduleSlot`（`StartAt`/`EndAt`，支持 simulation→published→frozen） | **没有 MRP 实体**（无物料需求计划），且无"按来源单号/产品查排产"的接口 |
| WMS | 库存 `WmsInventory`（`Quantity` / `LockedQuantity` / `SafetyStock` / `StockStatus`）| **齐套/缺料相关代码 0 行**——全库搜索无 `Kitting` / `Shortage` / `MaterialShort` |

按本轮决策（只读齐套），要做：

| 缺口 | 要建什么 |
|---|---|
| **物料齐套** | `KittingService`：订单行 SKU × 数量 → BOM 卷积算毛需求 → 比对 WMS 可用库存（`Quantity − LockedQuantity`，且质量状态可用）→ 输出齐套率 + 缺料清单 |
| **排产时间轴** | MES 加内部接口：按来源单号/产品查 `MesScheduleSlot` 的最早 `StartAt` / 最晚 `EndAt`（复用已有排产数据，不建 MRP 表） |
| **订单侧可见** | 工作台把"齐套率 + 缺料清单 + 计划开工/完工日"聚合成履约卡片 |

**改动量**：新增 1 个齐套服务 + 2~3 个内部接口 + 1 个工作台卡片；**0 张新表**（齐套实时算，不落表）。这是三块里唯一需要新建核心算法的。

### 2.3 货款动向 —— 已有约 60%

**已具备**：

- FIN `SalesDashboardDto` 已有成交额、已回款、未回款、回款率、客户数、客户/产品排行；
- 上一批（`c351305`）刚做完按 `SalesRepId` 的**服务端强制过滤**，李四只能看自己的数据；
- CRM 合同有 `CrmContract`、回款有 `CrmPayment`。

**三个缺口**：

| 缺口 | 要改什么 |
|---|---|
| 多时间窗口 | `BiService.GetSalesAsync` 现只接受单个 `periodId`，需支持**本月 / 本季度 / 半年 / 上年**四个窗口（按凭证/发票日期聚合） |
| 定金 vs 已结单 | `CrmPayment` **没有付款类型字段**（现仅 `Amount` / `PaymentMethod` / `PaymentDate` / `Status`），契约里郭志业 3 万定金只体现在金额里 → `CrmPayment` 加 `PaymentType`（deposit/balance/full）+ 存量库自愈 |
| 订单维度货款明细 | 看不到"某订单收了多少定金、还差多少、何时结清" → 新增按订单/合同聚合的货款明细接口 |

**改动量**：4~5 个后端文件 + 1 个前端页 + 实体加列 + 契约补定金定义。

---

## 3. 落地形态决策

### 3.1 为什么选"统一销售工作台"

用户选择了**统一工作台**（而非各系统分散补齐）。理由：

- 李四的主场在 CRM（客户/合同/提醒都在），且 CRM 已有成熟的跨系统调用模式可直接复用；
- 一屏看全，避免李四在 3~5 个系统间切换；
- 各系统内部接口必须复用李四的数据权限，否则工作台会把全公司数据聚给他（见第 5 节）。

### 3.2 为什么齐套只做"只读"

用户选择了**只读齐套 + 缺料清单 + 排产时间轴**，不做 MRP 自动下推。好处：

- **不建 MRP 表、不建净需求算法、不接审批流/回滚**——成本从 L/XL 降到 M；
- 足以回答李四真正关心的问题："我的订单缺什么料、什么时候能齐套排产"；
- "MRP 什么时候排产"用 MES 已有的 `MesScheduleSlot.StartAt/EndAt` 回答，无需新建物料需求计划。

> 若后续要升级到"齐套 + MRP 采购/生产建议"或"全自动下推"，可在 `KittingService` 之上扩展，本方案的齐套算法是其底座。

### 3.3 工作台放 CRM

复用 CRM 现有的 `PlmProductService` 跨系统模式：`IHttpClientFactory` + HMAC 签名（`InternalApiSecret`）+ 3s 超时 + 失败降级 + `CrossSystemStatus` 健康监控。各系统已有 `api/internal/*` 内部接口先例，新增接口沿用同一鉴权。

---

## 4. 详细设计

### 4.1 补货提醒

**到期判定**（`FollowUpReminderService`）：

```
today = 当前日期（月 = M）
dueDate = 本月 DayOfMonth（超出当月天数则取月末）
isDoneThisMonth = LastDoneMonth == "yyyy-MM"
status:
  - 已完成：isDoneThisMonth
  - 逾期：!isDoneThisMonth && today > dueDate
  - 今日到期：!isDoneThisMonth && today == dueDate
  - 未到期：!isDoneThisMonth && today < dueDate
```

**接口**：

```
GET    /api/follow-up-reminder             列表（现有）
GET    /api/follow-up-reminder/due         本月待办 + 逾期（新，工作台取数）
POST   /api/follow-up-reminder             新增（新）
PUT    /api/follow-up-reminder/{id}        编辑（新）
DELETE /api/follow-up-reminder/{id}        停用（新）
POST   /api/follow-up-reminder/{id}/done   标记本月完成（现有）
```

服务端按 `AssignedTo = 当前用户` 强制过滤（李四只看分配给自己的提醒），与 OMS/FIN 的数据范围口径一致。

### 4.2 物料齐套（WMS `KittingService`）

**算法**（复用 FIN `CostService` 已验证的 BOM 卷积公式）：

```
毛需求(物料 m) = Σ over 订单行 [ 行数量 × BOM用量(product→m) × (1 + 损耗率) ]
可用库存(m)  = Σ WmsInventory where 匹配 m: (Quantity − LockedQuantity)
               且 StockStatus ∈ 可用质量状态
缺料量(m)    = max(0, 毛需求(m) − 可用库存(m))
齐套率        = 满足物料项数 / BOM 物料项数（或按金额/数量加权，二选一写进口径）
```

**数据来源**（全部在契约内，跨库取数的既有约定）：

| 输入 | 来源 |
|---|---|
| 订单行 SKU × 数量 | OMS `oms_order_item`（内部接口按业务员 scope 取） |
| BOM 用量、损耗率 | `DemoCompanyProfile.Manufacturing[].Lines`（`BomLineSpec`） |
| 物料可用库存 | WMS `WmsInventory` |
| 计划开工/完工日 | MES `MesScheduleSlot.StartAt/EndAt` |

**物料编码匹配**（见第 7 节隐藏成本点 1）：BOM 按 `MAT-EY-xxx` 编码卷积，采购入库物料的编码目前塞在 `Spec` 前缀里，需先建立编码映射。

**接口**：

```
GET /api/internal/kitting?skuCode=&quantity=   → 齐套率 + 缺料清单（内部，供工作台）
```

### 4.3 排产时间（MES）

```
GET /api/internal/schedule/by-source?sourceNo=   → 计划开工/完工日（MesScheduleSlot 聚合）
```

按来源单号（生产工单 → 订单）或产品 SKU 反查 `MesSchedulePlan` / `MesScheduleSlot`，取最早 `StartAt`、最晚 `EndAt`，并带排产状态（simulation/published/frozen）。无需新建表。

### 4.4 货款动向（FIN + CRM）

**多窗口**（`BiService` 扩展）：

```
GET /api/bi/sales?window=month|quarter|halfyear|lastyear
```

在现有单 `periodId` 基础上加 `window` 参数，按凭证日期落窗口聚合成交额/回款/回款率。服务端强制 `SalesRepId = 当前用户`（沿用已落地的范围过滤）。

**定金字段**：`CrmPayment` 加 `PaymentType`（`deposit`/`balance`/`full`，默认 `full` 向后兼容），存量库自愈补列；契约补定金/尾款定义（郭志业 3 万定金标 `deposit`）。

**订单货款明细**：

```
GET /api/bi/sales/order-payments?window=   → 每笔订单：成交额 / 定金 / 已收 / 未收 / 结清日
```

### 4.5 工作台聚合（CRM `SalesWorkbenchController`）

```
GET /api/sales-workbench
```

响应结构：

```
{
  code, msg,
  data: {
    reminders:  [ 本月待办 + 逾期提醒 ],        // CRM，scope=AssignedTo
    orders:     [ { 订单号, 客户, 金额, 状态,
                    kitting: { rate, shortages }, // WMS
                    schedule: { startAt, endAt, status } // MES
                  } ],                            // OMS，scope=CreatedBy
    payments:   { deposits, settled, windows: {...} } // FIN，scope=SalesRepId
  }
}
```

**容错**：5 路取数任一失败按 `CrossSystemStatus` 降级（该区块显示"数据暂不可用"，不影响其他区块），与 CRM 现有跨系统调用一致。

---

## 5. 跨系统架构与数据权限

### 5.1 取数链路

```
                 ┌─ CRM 本地：提醒（DB 直查）
李四 → CRM 工作台 ┼─ OMS /api/internal/orders?scope        （HTTP + HMAC，scope=CreatedBy=3）
                 ├─ WMS /api/internal/kitting             （HTTP + HMAC）
                 ├─ MES /api/internal/schedule/by-source  （HTTP + HMAC）
                 └─ FIN /api/bi/sales?window              （HTTP + HMAC，scope=SalesRepId=3）
```

所有内部接口用 `InternalApiSecret` HMAC 签名，3s 超时，失败降级。

### 5.2 数据权限必须在 5 个系统都生效（关键约束）

| 系统 | 已有 scope | 工作台取数要求 |
|---|---|---|
| CRM 提醒 | 无（本次新增） | 按 `AssignedTo = 当前用户` 过滤 |
| OMS | ✅ 已落地（`361a2f0`，`CreatedBy`） | 内部订单接口复用 `ScopedUserId()` |
| FIN | ✅ 已落地（`c351305`，`SalesRepId`） | BI 窗口接口沿用服务端强制 |
| MES | 无 | 排产查询需按来源订单的归属过滤（或只返回经 OMS scope 校验过的单号） |
| WMS | 无 | 齐套本身不暴露全公司数据（按传入 SKU 算），但**入口 SKU 必须来自已鉴权的订单行** |

> 原则：**工作台不扩大任何用户的数据可见范围**——每块数据在其源系统就必须按李四身份过滤，工作台只做聚合展示，不做二次提权。

---

## 6. 开发细节清单

### 6.1 数据库

| # | 变更 | 类型 | 说明 |
|---|---|---|---|
| 1 | `crm_payment` +`PaymentType` 列 | ALTER（存量自愈） | deposit/balance/full，默认 full |
| 2 | 采购入库物料库存编码回填 | 数据自愈 | 把 `Spec` 前缀的 `MAT-EY-xxx` 回填到库存行的编码字段（见第 7 节） |
| 3 | 齐套结果 | **不落表** | 实时计算，0 张新表 |

### 6.2 后端

| # | 模块 | 文件 | 改动 |
|---|---|---|---|
| 1 | CRM | `FollowUpReminderController.cs` | 补 POST/PUT/DELETE + `/due` 端点 |
| 2 | CRM | `FollowUpReminderService.cs`（新） | 到期/逾期/本月完成计算 + `AssignedTo` scope |
| 3 | CRM | `SalesWorkbenchController.cs`（新） | 工作台聚合端点 |
| 4 | CRM | `SalesWorkbenchService.cs`（新） | 5 路取数 + 容错降级 |
| 5 | WMS | `KittingService.cs`（新） | BOM 卷积 + 库存比对 + 缺料清单 |
| 6 | WMS | `InternalKittingController.cs`（新） | 齐套内部接口 |
| 7 | MES | `InternalScheduleController.cs`（新） | 按来源单号查排产 |
| 8 | OMS | `InternalOrderController.cs`（新或扩展） | 按业务员 scope 的订单内部查询 |
| 9 | FIN | `BiService.cs` | 加 `window` 时间窗口 + 订单货款明细 |
| 10 | FIN | `BiController.cs` | 扩展 `/api/bi/sales` 参数 + `/order-payments` |
| 11 | CRM | `Entities.cs` / `DbContext` / `CrmDbSeeder.cs` | `PaymentType` 加列 + 自愈 + 定金种子 |
| 12 | 契约 | `DemoCompanyProfile.cs` | 补其他客户提醒、定金/尾款、齐套口径常量 |

### 6.3 前端

| # | 文件 | 改动 |
|---|---|---|
| 1 | CRM `views/SalesWorkbench.vue`（新） | 工作台页：待办 + 订单履约卡 + 货款看板 |
| 2 | CRM `views/FollowUpReminder.vue` | 新建/编辑提醒弹窗 |
| 3 | CRM `router` / 菜单 | `/sales-workbench` 路由 + 李四菜单项 |
| 4 | CRM `api/` | 工作台 + 提醒维护接口与类型 |

### 6.4 工作量

| 阶段 | 内容 | 工作量 |
|---|---|---|
| CRM 提醒补齐 | 3 端点 + 到期服务 + 弹窗 | S~M |
| FIN 货款多窗口 + 定金拆分 | BI 扩展 + 加列 + 前端 | M |
| WMS 齐套 + MES 排产接口 | 齐套算法 + 3 内部接口 + 编码坑 | L |
| CRM 工作台聚合 | 聚合服务 + 页面 + 权限接线 | M~L |
| 测试与文档 | 各模块测试 + vue-tsc + 文档 | M |
| **合计** | | **XL（约 2～3 周）** |

---

## 7. 两个隐藏成本点（动手前必须知道）

### 7.1 WMS 物料库存缺可用的编码索引

`WmsInventory` 实体**有** `ProductCode` / `PlmProductId` 字段，但采购入库物料走的是 `WmsInboundItem`，只填了 `ProductName` 和 `Spec = "{MaterialCode} · {规格}"`（如 `MAT-EY-001 · 盲盒公仔白胚`），**没有把物料编码写进 `ProductCode`，也没有 `PlmProductId`**。而 BOM 是按 `MAT-EY-xxx` 编码卷积的。

影响：齐套按物料编码查库存时匹配不上。两个解法（开工前选定）：

- **A（推荐）**：入库转库存时把 `MaterialCode` 回填到库存行的 `ProductCode`（或新增 `MaterialCode` 列），一劳永逸；
- **B（临时）**：齐套时解析 `Spec` 前缀（split `" · "` 取第一段）做匹配——不改数据，但脆弱、依赖字符串格式。

> 好消息：BOM 与损耗率在契约里完整（`ManufacturingSpec.Lines`），卷积公式有 FIN `CostService` 的现成先例：`用量 × (1+损耗率) × 数量`。算法不是难点，数据映射才是。

### 7.2 李四的数据权限要在 5 个系统都生效

OMS（`CreatedBy`）与 FIN（`SalesRepId`）的服务端强制过滤已在上一批完成。工作台聚合时，**每个源系统的内部接口都必须按李四身份过滤**，否则工作台会把全公司数据聚给他。MES/WMS 需新增范围校验（见 5.2）。这是本方案最容易出错、也最该优先测试的部分。

---

## 8. 实施顺序

前三块互相独立可并行，第 4 块收口：

| 步骤 | 内容 | 依赖 |
|---|---|---|
| **1. CRM 提醒补齐**（轻） | 让"其他客户也能配提醒"立刻可用 | 无 |
| **2. FIN 货款多窗口 + 定金拆分**（中） | 复用现有销售看板 | 无 |
| **3. WMS 齐套 + MES 排产接口**（重） | 核心算法，含 7.1 编码坑 | 开工前先定 7.1 解法 |
| **4. CRM 工作台聚合**（中） | 一屏看全 | 依赖 1/2/3 的接口 |

建议先走第 1、2 步快速见效并验证权限口径，再攻第 3 步的齐套算法，最后第 4 步收口。

---

## 8.5 落地进度（2026-12-18 更新）

| 阶段 | 内容 | 状态 |
|---|---|---|
| 第 1 步 | CRM 跟进提醒 + `/home` 本月待办卡片（YE-24 / YE-27） | ✅ 已落地 |
| 第 2 步 | WMS `KittingService` + 物料库存播种/编码回填 + 齐套内部接口（YE-28） | ✅ 已落地 |
| 第 3 步 | MES 排产查询（按 SKU 反查工单时间轴，非 MRP 运算）+ 内部接口（YE-28） | ✅ 已落地 |
| 聚合落点 | OMS `/order/{id}/fulfillment-detail` 聚合齐套+排产（订单详情区块展示），权限沿用 OMS `CreatedBy` 范围；3s 超时区块降级 | ✅ 已落地（YE-28） |
| 链路可查性 | 库存页维度文案修正 + 齐套检查弹窗；MES 工单搜索 + 工序报工弹窗；排产资源/日历/计划种子 + 看板自动定位日期；出库单搜索（YE-29） | ✅ 已落地 |
| 销售流程看板 | CRM `/sales-workbench`：`SalesWorkbenchService` 聚合 OMS 订单 + WMS 齐套/出库 + MES 排产/工单状态五步流程，刷新按钮 + 异常跳转链接（业务员仅本人订单，管理员全量）（YE-30） | ✅ 已落地 |
| 货款动向 | FIN `PaymentMovementService`：定金 / 已结单 / 待收余额 + 本月·本季度·半年·上年成交量与回款（按业务员隔离），`GET /api/internal/payment-movement` 接入 CRM `/sales-workbench` 货款动向区块（3 汇总卡 + 4 窗口卡 + 明细，独立降级）；`fin_ar_receipt`/`crm_payment` 加 `PaymentType` 并自愈（YE-31） | ✅ 已落地 |
| 异常跳转可回原页 | 看板异常链接进入 WMS 库存/出库、MES 工单/排产、OMS 订单等深层页面时保留原地址：未登录先跳 UMC，认证后按 OIDC `state.returnTo` 白名单回原页面（全系统统一）；上游超时改中文提示，WMS 库存页加 15s 超时与失败重试 | ✅ 已落地（登录回跳修复） |

YE-28 采用方案 A（编码回填 `ProductCode` + 存量 Spec 兜底）解决 7.1 编码坑；齐套口径为项数口径（满足项数/BOM 项数），实时计算不落表；排产只回答"已排产工单的开工/完工日"，系统无 MRP 运算表。

---

## 9. 验收标准

1. 李四登录工作台，首页可见本月到期/逾期的缺货询问提醒（含福州天成超市 23 日提醒），且只见分配给自己的提醒
2. 可为其他客户新增/编辑/停用提醒；标记本月完成后不再重复提醒
3. 工作台订单卡片显示：订单状态、齐套率、缺料清单（物料编码 + 缺口数量）、计划开工/完工日与排产状态
4. 齐套结果对三款易潮玩产品可验证：按 BOM 卷积的毛需求与 WMS 可用库存比对正确，缺料清单与库存实际一致
5. 货款看板可分本月/本季度/半年/上年四窗口展示成交量、定金、已结单；定金与尾款按 `PaymentType` 正确拆分
6. **数据权限**：李四在工作台看到的所有数据均限于其本人范围（OMS CreatedBy=3 / FIN SalesRepId=3 / CRM AssignedTo=3）；越权访问返回空或 404
7. 任一源系统不可用时，工作台对应区块降级显示、不影响其他区块
8. 各模块全量测试通过、前端 `vue-tsc` 与构建通过；存量库升级不丢数据、自愈可重复执行

---

## 附：设计原则

- **统一入口、分散权威**：工作台只聚合展示，数据的权威与权限过滤仍在各源系统，工作台不二次提权
- **单一真相源**：提醒口径、定金定义、齐套损耗率全部进 `DemoCompanyProfile.cs`
- **算法复用**：齐套卷积复用 FIN `CostService` 已验证的 BOM 公式，不另起炉灶
- **不落中间表**：齐套实时算，避免中间态数据一致性问题
- **幂等与自愈**：种子按业务键判重，存量库加列幂等可重复
- **失败降级**：跨系统取数 3s 超时 + 区块级降级，不让一个系统拖垮整个工作台
- **向后兼容**：`PaymentType` 默认 full、新增接口均可选参数，既有调用方零改动
