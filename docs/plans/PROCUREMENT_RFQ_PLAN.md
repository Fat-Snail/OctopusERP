# 盲盒采购询价（RFQ）模块规划

> **文档性质**：模块架构规划与开发规格；需求追踪见 [REQUIREMENTS_YIYOU_SIMULATION.md](../requirements/REQUIREMENTS_YIYOU_SIMULATION.md)（YE-34 / SRC-10）。
> **创建日期**：2026-12-20
> **触发来源**：用户以「采购李梅为生肖系列盲盒备货、MC 黄建伟按生产计划算出需采购 PVC 公仔半成品（白模）+ 盲盒包装套件（外盒/内托/角色卡）」为场景，要求把**询价前准备、询价与比价、交期跟催与异常、对账与台账**四段重复工作落到 OctopusERP。
> **本轮决策**：① 询价不是"一张单一个价"，升级为 `RFQ 单头 → 询价行（规格快照）→ 供应商报价头 → 分项报价行 → 阶梯价`；② 供应商门户的单单价 `MesSupplierQuote` 保留不动（兼容），新增 RFQ 询价层；③ 模具先按"台账 + 报价行"建模（可用 `AmortizeMode` 区分摊入单价/单独报价/一次性），不急着进 FIN 固定资产；④ 李梅、黄建伟加入 UMC，分别登录见「采购工作台」「MC 物控工作台」。
> **工作量口径**：S（半天～1 天）/ M（2～5 天）/ L（1～2 周）。

---

## 1. 目标与范围

### 1.1 要解决的问题

| 现状 | 目标 |
|---|---|
| `MesSupplierQuote` 只有 `ProductName/Sku/Quantity/UnitPrice`，一个总价 | 分项报价：素体 / 喷漆移印 / 模具 / 包装 分行报，能看出"贵在哪" |
| 全库无阶梯价概念 | 按量分档：≤500 / 501-2000 / 2001-5000 / >5000，按首单量自动取档 |
| 无模具台账 | 归属（甲方/供应商/共担）、寿命模次、摊销方式、隐藏款独立模具 |
| PR→PO 时 `Spec = null`，规格在转单时丢了 | RFQ 行携带 **PLM 规格快照**，转 PO 时一并写入 `MesPurchaseItem.Spec` |
| PO 只有单个 `ExpectedDelivery` | 里程碑逐段计划 vs 实际（开模→泥样→注塑→上色→组装→包装） |
| 无来料检验（IQC） | 抽检数量/不良类型/处置（接收/返工/退货/补货/让步），带补货交期 |
| 无供应商绩效 | 交期达成率、质量合格率、异常次数、采购金额自动汇总 |
| 集团角色都看同一页 | 李梅=采购工作台；黄建伟=MC 物控工作台；按角色进对应页面 |

### 1.2 范围

**做**：RFQ 询价单与拆项报价、阶梯价与自动取档、比价看板、定标与转采购单、模具台账、交期里程碑、IQC 来料检验、供应商绩效台账、采购工作台、MC 物控工作台、UMC 账号/角色/菜单、MES 演示数据。

**不做（本轮）**：供应商门户 RFQ 在线应答改造（保留现有 `MesSupplierQuote` 轻量门户；本轮 RFQ 报价由采购员在 MES 录入/代供应商录入）、模具固定资产折旧入账（FIN 侧已支持 `FinFixedAsset`，后续可接）、OCR/电子签、邮寄询价单导出。

---

## 2. 现状盘点

### 2.1 可复用（不重建）

| 能力 | 实现 | 说明 |
|---|---|---|
| 规格属性体系 | PLM `PlmAttribute` / `CategoryAttribute` / `ProductAttributeValue` | 材质/尺寸/工艺/克重可直接序列化进 RFQ 行 `SpecJson` 快照 |
| 制造 BOM | PLM `ManufacturingSpec` → MES `MesBom/MesBomItem` | MRP 单层展开得到采购缺口 |
| 采购申请 | `MesPurchaseRequisition/Item`（draft→submitted→approved→converted） | RFQ 可从 PR 行带出物料 |
| 采购单 | `MesPurchaseOrder/Item`（含 `Spec`、`UnitPrice`、`Amount`） | 定标后生成 PO |
| 供应商 | `MesSupplier`（`Category` = packaging / semi_finished / sticker，`Level`） | 盲盒 3 家工厂直接挂此表 |
| 供应商门户 | `PortalController` + `MesSupplierQuote`/`Shipment`/`Qualification` | 保持不动，不影响门户测试 |
| 三单匹配 | FIN `FinSupplierInvoice` + `PurchaseMatchingService` + WMS 入库 `MesPurchaseItemId`/`PurchaseUnitPrice` | 已有，不重建；采购工作台只做汇总展示 |
| 审批 | OA `purchase_order` 流程 + `PurchaseApprovedListener` | 转出的 PO 仍走既有采购审批 |

### 2.2 缺口

| 缺口 | 说明 |
|---|---|
| **无 RFQ 主体** | 没有"询价单头 + 询价行 + 多家供应商报价"的结构；`MesSupplierQuote` 只是门户单条记录 |
| **无分项报价** | 不能把「素体 8.5 / 模具摊销 1.2 / 包装 4.5」拆开比 |
| **无阶梯价** | 无 `MinQty/MaxQty/UnitPrice` 阶梯表，无法回答"量大了能便宜多少" |
| **无模具台账** | "模具"仅作为工序代号 `OP-EY-MOLD` 存在，不是资产/费用对象 |
| **无里程碑** | 只有一个 `ExpectedDelivery` 日期，无法分阶段跟催 |
| **无 IQC** | 仅有 OEE 质量率与 WMS 退货质检分级；无来料抽检与不良处置 |
| **无供应商绩效** | 无交期达成率/异常次数台账 |
| **无采购工作台 / MC 工作台** | 李梅、黄建伟账号要能看到自己的待办与指标 |

---

## 3. 数据模型（MES）

### 3.1 P0：RFQ 询价层

**`mes_rfq`（询价单头）**

| 字段 | 说明 |
|---|---|
| `RfqId` / `RfqCode` / `Title` | 主键 / 单号 `RFQ-YYYYMMDD-NNN` / 标题（如"生肖系列盲盒备货询价"） |
| `SourceRequisitionId?` | 来源采购申请（MRP 缺口） |
| `BuyerId` | 采购员 UMC UserId（李梅=511） |
| `RequiredDate?` | 需求到货日 |
| `EstFirstBatchQty` / `EstAnnualQty` | 首单预估量（5000 套）/ 年度返单预估（3 万套） |
| `Status` | `draft` 草稿 → `sent` 已发出 → `quoted` 已收报价 → `awarded` 已定标 → `converted` 已转采购单 / `cancelled` 已取消 |
| `AwardQuoteId?` / `AwardSupplierId?` / `AwardedAt?` | 定标结果 |
| `ConvertedPurchaseOrderId?` | 定标后生成的采购单 |
| `Remark` / `CreatedBy` / `CreatedAt` / `UpdatedAt` | |

**`mes_rfq_item`（询价行——可报价颗粒度）**

| 字段 | 说明 |
|---|---|
| `RfqItemId` / `RfqId` / `LineNo` | |
| `MaterialCode` / `MaterialName` / `Unit` / `Quantity` / `RequiredDate?` | |
| `SpecJson` | **规格快照**（来自 PLM 属性：材质、尺寸、上色要求、磁吸配件、克重、工艺、防伪）——询价时冻结，设计变更不回溯影响已报价 |
| `Remark?` | |

**`mes_rfq_quote`（供应商报价头）**

| 字段 | 说明 |
|---|---|
| `QuoteId` / `RfqId` / `SupplierId` | |
| `Status` | `invited` 已邀价 / `submitted` 已报价 / `selected` 已中标 / `rejected` 未中标 |
| `TaxIncluded` / `FreightIncluded` | 商务条款：含税？含运费？ |
| `QuoteRemark` / `InvitedAt` / `QuotedAt` / `ValidUntil?` | |
| `TotalAmount` | 按首单量自动核算的合计（不含模具单独项时为可比值） |
| `DeliveryDays?` | 整包交期天数 |

**`mes_rfq_quote_line`（分项报价行）**

| 字段 | 说明 |
|---|---|
| `QuoteLineId` / `QuoteId` / `RfqItemId` | 一行挂在某询价行下 |
| `CostType` | `material` 素体·白模 / `process` 喷漆·移印 / `tooling` 模具 / `packaging` 包装套件 / `other` |
| `ItemName` / `SpecText?` / `Unit` | 如"PVC 公仔素体（含喷漆）" |
| `UnitPrice` / `Quantity` | 基准单价（无阶梯时用）；数量（模具费默认 1，包装按套） |
| `TaxIncluded` / `FreightIncluded` / `Note?` | 每行可单独标明"模具摊销含否" |

**`mes_rfq_quote_tier`（阶梯价）**

| 字段 | 说明 |
|---|---|
| `TierId` / `QuoteLineId` / `MinQty` / `MaxQty?` / `UnitPrice` | 如 ≤500 → 23.75；501-2000 → 21.0；2001-5000 → 19.0；>5000 → 17.75。`MaxQty=null` 表示无上限 |

取价规则：`MinQty ≤ qty 且 (MaxQty 为空 或 qty ≤ MaxQty)` 命中档位；未命中回退 `UnitPrice`。

### 3.2 P1：模具台账 + 交期里程碑

**`mes_tooling`（模具/工装台账）**

| 字段 | 说明 |
|---|---|
| `ToolingId` / `ToolingCode` / `Name` | `TL-YYYYMMDD-NNN` |
| `ToolingType` | `injection` 注塑模 / `hidden_variant` 隐藏款独立模 / `blister` 吸塑模 |
| `MaterialCode?` / `SupplierId?` | 对应物料 / 开模厂家 |
| `Ownership` | `company` 甲方出模 / `supplier` 供应商承担 / `shared` 共担 |
| `AmortizeMode` | `unit_price` 摊入单价 / `separate` 单独报价 / `one_time` 一次性费用 |
| `Cost` / `AmortizedQty` | 模具费 / 计划摊销数量 |
| `LifeShots?` / `UsedShots` | 预计寿命模次（如 3 万）/ 已用模次 |
| `Status` | `pending` 待开模 / `in_progress` 开模中 / `trial` 试模 / `mass_production` 量产 / `retired` 退役 |

**`mes_purchase_milestone`（交期里程碑）**

| 字段 | 说明 |
|---|---|
| `MilestoneId` / `PurchaseId` / `Sequence` | 挂采购单 |
| `Name` | 开模 / 泥样确认 / 注塑 / 上色 / 组装 / 包装 / 发货 |
| `PlannedDate` / `ActualDate?` | 计划 vs 实际 |
| `Status` | `pending` / `in_progress` / `done` / `delayed` |
| `Note?` / `UpdatedAt` | |

延迟判定：`ActualDate == null && PlannedDate < today` → 自动标 `delayed` 并在工作台提醒。

### 3.3 P2：IQC 来料检验

**`mes_iqc_inspection`**

| 字段 | 说明 |
|---|---|
| `InspectionId` / `InspectionCode` | `IQC-YYYYMMDD-NNN` |
| `PurchaseId` / `SupplierId` / `InboundId?` | 关联采购单/供应商/入库单 |
| `InspectedQty` / `QualifiedQty` / `DefectQty` | 抽检数 / 合格 / 不良 |
| `DefectType` | `scratch` 刮花 / `color` 色差 / `hot_stamp_offset` 烫金偏移 / `damage` 破损 / `other` |
| `Disposition` | `accept` 接收 / `rework` 返工 / `return` 退货 / `replace` 补货 / `concession` 让步接收 |
| `ReplacementDueDate?` / `PhotoUrl?` / `Remark?` | 补货交期 / 照片 / 备注 |
| `InspectedBy` / `InspectedAt` | |

### 3.4 P3：供应商绩效（计算视图，不建表）

`SupplierScorecardService.GetScorecardsAsync()` 从 `MesPurchaseOrder + MesPurchaseMilestone + MesIqcInspection` 汇总：

| 指标 | 口径 |
|---|---|
| `PoCount` / `TotalAmount` | 采购单数 / 采购金额合计 |
| `DeliveredCount` / `OnTimeCount` / `OnTimeRate` | 已交付单数（里程碑全 done 或 PO 已入库）中，最后里程碑 `ActualDate ≤ PlannedDate` 的占比 |
| `InspectionCount` / `DefectQty` / `DefectRate` | 检验次数 / 不良数 / 不良率 |
| `ExceptionCount` | IQC `Disposition != accept` 次数（异常次数） |
| `QualityRate` | `1 − DefectQty / InspectedQty` |

### 3.5 三单匹配（复用 FIN）

FIN 已有 `FinSupplierInvoice` 三单匹配（订单/收货/发票）。本轮不重建，只在 FIN 增加内部汇总接口 `GET /api/internal/matching-summary`（X-Internal-Secret），供 MES 采购工作台汇总展示：待匹配 / 已匹配 / 异常计数与明细，超时 3s 降级不阻断。

---

## 4. 服务与接口

### 4.1 `RfqService` / `RfqController`（路由 `/api/rfq`）

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | `/api/rfq` | 列表（`keyword`/`status` 筛选），返回询价行数、报价家数、状态、首单量 |
| GET | `/api/rfq/{id}` | 详情：询价行 + 全部供应商报价（含分项行与阶梯） |
| POST | `/api/rfq` | 创建（可带 `sourceRequisitionId` 从 PR 带出物料；`items` 手填；`buyerId` 默认当前用户） |
| PUT | `/api/rfq/{id}` | 修改（仅 draft） |
| POST | `/api/rfq/{id}/send` | 发出询价：`draft → sent`，为 3 家供应商创建 `invited` 报价头 |
| POST | `/api/rfq/{id}/quotes` | 录入供应商分项报价（可覆盖草稿/已报）：`submitted`；RFQ `sent/quoted → quoted` |
| GET | `/api/rfq/{id}/compare` | 比价看板：按供应商 × 成本类型矩阵、阶梯价、交期、合计与长期成本测算 |
| POST | `/api/rfq/{id}/award` | 定标：选中某报价 `selected`，其余 `rejected`，RFQ `awarded` |
| POST | `/api/rfq/{id}/convert-to-po` | 定标转采购单：按首单量取阶梯价生成 `MesPurchaseOrder`（`Spec` 带入询价行规格），RFQ `converted` |
| POST | `/api/rfq/{id}/cancel` | 取消（非 converted） |

权限：写操作 `mes:rfq:manage`；读操作登录即可（MES 一贯口径）。

### 4.2 其它控制器

| 控制器 | 路由 | 说明 |
|---|---|---|
| `ToolingController` | `/api/tooling` | 模具台账 CRUD（写 `mes:tooling:manage`） |
| `MilestoneController` | `/api/milestone` | 里程碑：按 `purchaseId` 列出、新增、更新实际日期/状态（写 `mes:tooling:manage`） |
| `IqcController` | `/api/iqc` | IQC 检验记录：列表、新增、修改处置（写 `mes:iqc:manage`） |
| `SupplierController` 增 `/scorecard` | `/api/supplier/scorecard` | 供应商绩效台账 |
| `WorkbenchController` | `/api/buyer-workbench`、`/api/mc-workbench` | 两个工作台聚合 |

### 4.3 工作台聚合口径

**采购工作台（李梅）**
- 待办：草稿 RFQ、已发待报价、已报待比价/定标、已定标待转 PO
- 报价到期提醒（`ValidUntil` 临近/过期）
- 交期里程碑逾期（`delayed`）
- 待处理 IQC 异常（`Disposition != accept`）
- 三单匹配概览（FIN 内部接口，降级提示）
- 供应商绩效 Top（按采购金额）
- 模具状态概览

**MC 物控工作台（黄建伟）**
- 最新 MRP 采购缺口（最近一次 MRP run 的 `buy` 建议数 + Top 明细）
- 采购申请待办（draft/submitted/approved 计数 + 明细）
- 在途采购单（未完成 + 预计到货）
- 缺料/临期预警（PR 明细 `RequiredDate` 临近）
- 模具/里程碑风险
- 快捷入口（MRP、PR、PO、RFQ）

---

## 5. UMC 账号与菜单

| 账号 | UserId | 用户名 | 显示名 | 角色 | RoleId | 默认工作台 |
|---|---|---|---|---|---|---|
| 采购李梅 | 511 | `limei` | 李梅 | `yiyi_buyer` 易尤采购员 | 12 | `/buyer-workbench` |
| 物控黄建伟 | 512 | `huangjianwei` | 黄建伟 | `yiyi_mc` 易尤物控 MC | 13 | `/mc-workbench` |

- 密码统一 `Admin@123`（与既有演示账号一致）。
- 部门归属：易尤集团→易潮玩→供应链部（`DeptId=506`）。
- MES 权限映射（`MesPermissions.PlatformRoleMap`）：`yiyi_buyer` → 询价/模具/IQC/采购/供应商管理；`yiyi_mc` → MRP/生产订单/工单/排程。
- MES 菜单（`BusinessMenuSeeder` 增量）：
  - 工作：采购工作台 `/buyer-workbench`、MC 物控工作台 `/mc-workbench`
  - 采购：询价管理 `/rfq`、模具台账 `/tooling`、来料检验 `/iqc`
  - 分析：供应商绩效 `/supplier-scorecard`
- 菜单授权：`limei`/`huangjianwei` 各自角色授 `工作台`(menuId 1) + 全部 MES 系统菜单；`yiyi_buyer` 额外授予采购相关；`yiyi_mc` 授予计划/生产相关。

---

## 6. 前端页面（MES）

| 路由 | 页面 | 说明 |
|---|---|---|
| `/rfq` | 询价管理列表 | 状态筛选、新建询价（从 PR 带出或手填）、查看/发送 |
| `/rfq/:id` | RFQ 工作台 | 询价行规格、供应商报价录入（拆项 + 阶梯）、比价看板、定标、转 PO |
| `/buyer-workbench` | 采购工作台 | 李梅首页：待办、到期提醒、逾期里程碑、IQC 异常、对账概览 |
| `/mc-workbench` | MC 物控工作台 | 黄建伟首页：MRP 缺口、PR 待办、在途采购、缺料预警 |
| `/tooling` | 模具台账 | 列表、新增/编辑、寿命与摊销 |
| `/iqc` | 来料检验 | 列表、新增检验、不良类型与处置 |
| `/supplier-scorecard` | 供应商绩效 | 交期达成率/质量合格率/异常次数/采购金额 |

HomeView：根据 `userStore.roles` 识别 `yiyi_buyer` / `yiyi_mc`，显示「进入我的工作台」快捷卡（默认首页仍为生产看板）。

### 演示数据（生肖系列盲盒）

- 新增 3 家「盲盒综合厂」供应商：`SUP-EY-006` 东莞潮玩一厂、`SUP-EY-007` 汕头澄海玩具二厂、`SUP-EY-008` 揭阳榕城盲盒三厂（品类 `semi_finished`）。
- 新增 2 个物料：`MAT-EY-009` 生肖盲盒·公仔白模（PVC 素体 6cm 含磁吸）、`MAT-EY-010` 生肖盲盒·包装套件（外盒 350g 白卡覆哑膜局部烫金 + 吸塑内托 + 角色卡 + 镭射防伪贴）。
- 种子 RFQ `RFQ-20261220-001`「生肖系列盲盒备货询价」，首单 5000 套、年度返单 30000 套；三家供应商按用户示例报价：
  - A 厂：素体 8.5（含喷漆）+ 模具摊销 1.2 + 包装 4.5 = 14.2
  - B 厂：素体 7.8 + 模具摊销 2.0 + 包装 4.2 = 14.0
  - C 厂：素体 9.2 + 模具摊销 0.8 + 包装 5.0 = 15.0
  - 每项带 4 档阶梯价（≤500 / 501-2000 / 2001-5000 / >5000）。
- 模具台账 3 条（含 `hidden_variant` 隐藏款独立模）；PO-EY-003 等挂里程碑；1 条 IQC 异常（刮花/补货）。

---

## 7. 分期落地

| 阶段 | 内容 | 状态 |
|---|---|---|
| **P0** | RFQ 五表 + 状态机 + 分项报价 + 阶梯价 + 比价 + 定标转 PO | ✅ |
| **P1** | 模具台账 + 交期里程碑（逾期判定） | ✅ |
| **P2** | IQC 来料检验 + 异常处置 | ✅ |
| **P3** | 供应商绩效 + 三单匹配汇总 + 采购工作台 + MC 工作台 | ✅ |

---

## 8. 验收清单

1. 李梅登录，进入「采购工作台」，可见 RFQ 待办、报价到期、逾期里程碑、IQC 异常。
2. 黄建伟登录，进入「MC 物控工作台」，可见 MRP 缺口、PR 待办、在途采购。
3. `/rfq` 可见「生肖系列盲盒备货询价」；`/rfq/:id` 可见 3 家供应商分项报价与阶梯价，比价看板合计 A=14.2 / B=14.0 / C=15.0（首单 5000 套）。
4. 切换数量档位，单价随阶梯变化（500 以下 23.75 → 5000 以上 17.75）。
5. 定标 B 厂 → 转采购单，采购明细带规格快照，金额按 5000 套阶梯价核算；RFQ 状态 `converted`。
6. `/tooling` 可见模具台账（含隐藏款独立模、寿命、摊销方式）。
7. 采购单里程碑可见开模/泥样/注塑/上色/组装/包装，逾期自动 `delayed`。
8. `/iqc` 可录入来料检验（刮花/色差/烫金偏移）并选处置，补货带入补货交期。
9. `/supplier-scorecard` 可见各供应商交期达成率、质量合格率、异常次数。
10. 李梅 / 黄建伟 在 MES 无权限访问越权写操作返回 403。
11. MES、UMC 及全部模块回归通过，`vue-tsc` 通过。

---

## 9. 落地与验证记录

| 项 | 结果 |
|---|---|
| MES 新增测试 `RfqProcurementTests`（12 个用例：种子幂等、阶梯取价、规格快照、RFQ 生命周期、三家比价与年反超、模具、里程碑逾期、IQC 异常队列、绩效台账、采购/MC 工作台、权限） | 12/12 通过 |
| MES 全量 | 201/201 通过 |
| UMC 全量（含 `YiYouDemoAccountTests`：`limei`/`huangjianwei` 账号、角色、部门、登录、菜单、幂等） | 331/331 通过 |
| 其余模块回归 | PLM 90、FIN 131、CRM 130、WMS 525、OMS 128、OA 163、HRM 41、Retail 134、Gateway 38，全部通过 |
| 前端 | `vue-tsc --noEmit -p tsconfig.app.json` 0 错误；`vite build` 成功（含 7 个新视图 chunk） |
| 验收方式 | 未启动任何服务；代码保持本地未提交，待人工验收后提交 |
