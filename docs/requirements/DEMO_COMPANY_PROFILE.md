# 易尤集团 / 易潮玩 — 演示公司主数据契约

> 本文件是演示数据的**单一真相源**：定义虚拟公司"易尤集团 → 易潮玩"的组织架构、电商渠道、上下游主数据。
> 各模块 `DbSeeder` 从 C# 契约 `OctopusCommon/Seeding/DemoCompanyProfile.cs` 取值，禁止散落硬编码。
> 约定对齐 `.claude/rules/seed-data.md` 与 `ADR-007`（列级自愈）：追加式、幂等、独立编号段、不污染既有断言。

---

## 1. 公司背景（用户提供，口述整理）

| 项 | 内容 |
|---|---|
| 集团 | **易尤集团** |
| 核心子公司 | **易潮玩** — 潮玩品类的研发与销售 |
| 定位 | 产、供、销一条龙的综合公司 |
| 国内渠道 | 阿里巴巴潮玩店铺 5 家；百度百家号推广；抖音定制号 |
| 海外渠道 | 亚马逊、速卖通（AliExpress）、Shopify 等多平台店铺 |
| 上游供应商 | 多家，品类为**包装 / 半成品 / 贴纸** |
| 下游 | 客户、代理商、加盟商 |

---

## 2. 编号段约定（与既有演示数据隔离）

| 实体 | 编号前缀 | 示例 | 说明 |
|---|---|---|---|
| 组织（DeptId） | `500+` 段 | 500=易尤集团，501=易潮玩 | 避开既有 1–11、100–107 |
| 渠道 ChannelCode | `ALIBABA` / `ALIEXPRESS` / `BAIDU` | `ALIBABA` | 复用既有 DOUYIN/AMAZON/SHOPIFY，新增 3 个 |
| 店铺 ShopCode | `EY-` | `EY-ALI-01` / `EY-AMZ-DE` | 独立段，绝不复用 AMZ-DE/SHP-EU 等链路店铺 |
| 供应商 SupplierCode | `SUP-EY-` | `SUP-EY-001` | 避开 SUP-001~004 |
| 客户 CustomerCode | `CUS-EY-` | `CUS-EY-001` | 避开 CUS-20260101-* / CUS-GARM-* |
| 生产工单 WorkOrderCode | `WO-EY-` | `WO-EY-001` | 固定 WorkOrderId 9801+，避开既有 WO-2024* |
| 完工入库单 InboundCode | `IN-PRD-EY-` | `IN-PRD-EY-001` | 固定 InboundId 9901+，与采购入库 `IN-EY-` 区分 |

> **跨库固定 ID 段一览**（互不重叠，由 `ChiChaoWanEndToEndChainTests` 断言唯一性）：
> PLM 成品 9001+ ｜ PLM 半成品产品 9101+ ｜ PLM 物料 9301+ ｜ MES 采购单 9401+ ｜ WMS 采购入库 9501+ ｜ OMS 订单 9601+ ｜
> WMS 销售出库 9701+ ｜ MES 工单 9801+ ｜ WMS 完工入库 9901+。

> **幂等 marker**：组织=根节点名称"易尤集团"；渠道/店铺=ChannelCode / ShopCode；供应商=SupplierCode；客户=CustomerCode。存在即跳过，重启无副作用。

---

## 3. 组织架构 → UMC 部门树

```
易尤集团 (500, ParentId=0)
└── 易潮玩 (501, ParentId=500)
    ├── 研发设计部 (502)
    ├── 电商运营部 (503)
    │   ├── 国内电商组 (504)   ← 阿里5店 / 抖音 / 百家号
    │   └── 海外电商组 (505)   ← 亚马逊 / 速卖通 / Shopify
    ├── 供应链部 (506)         ← 对接包装/半成品/贴纸供应商
    └── 渠道经销部 (507)       ← 对接客户/代理商/加盟商
```

- 落点：`OctopusUMC.Infrastructure/Persistence/DbSeeder.SeedCompanyProfileDepts`（新增独立方法，主种子后调用）。
- 用户归属演示：admin 兼任易潮玩供应链部（副部门），可验证跨公司人员管理（不改动既有主部门=3 的断言）。

---

## 4. 电商渠道 → OMS Channel + Shop

| ChannelCode | 渠道名 | ChannelType | 店铺 ShopCode（Region / Currency） |
|---|---|---|---|
| `ALIBABA` | 阿里巴巴 1688 | marketplace | `EY-ALI-01` ~ `EY-ALI-05`（国内 / CNY）潮玩 1–5 店 |
| `DOUYIN` | 抖音（复用既有） | marketplace | `EY-DY-CUSTOM`（国内 / CNY）易潮玩定制号 |
| `BAIDU` | 百度百家号 | promotion（新增枚举值） | `EY-BD-PROMO`（国内 / CNY）内容推广位 |
| `AMAZON` | 亚马逊（复用既有） | marketplace | `EY-AMZ-US`（海外 / USD）、`EY-AMZ-DE`（海外 / EUR） |
| `ALIEXPRESS` | 速卖通 | marketplace | `EY-AE-EU`（海外 / EUR） |
| `SHOPIFY` | Shopify（复用既有） | self_built | `EY-SHP-EU`（海外 / EUR） |
| `WECHAT_PRIVATE` | 企微私域 | private_domain | （私域客户运营渠道，不建订单店铺） |

> **注意**：`BAIDU` 渠道的 `ChannelType=promotion` 是本轮新增的渠道类型（内容推广，不直接产生订单）。`WECHAT_PRIVATE` 为私域渠道，仅承载线索来源与定制客户运营。
> 落点：`OctopusOMS.Api/Persistence/OmsDbSeeder.SeedCompanyProfileShops`（新增独立方法，基准种子后调用）。

---

## 5. 上游供应商 → MES MesSupplier（新增 Category 字段）

| SupplierCode | 名称 | Category |
|---|---|---|
| `SUP-EY-001` | 东莞彩印包装 | `packaging`（包装） |
| `SUP-EY-002` | 广州礼盒制品 | `packaging` |
| `SUP-EY-003` | 深圳潮玩半成品 | `semi_finished`（半成品） |
| `SUP-EY-004` | 义乌潮玩配件 | `semi_finished` |
| `SUP-EY-005` | 中山贴纸工艺 | `sticker`（贴纸） |

- 新增常量类 `SupplierCategories`（`OctopusCommon/Seeding`）：packaging / semi_finished / sticker，含 `Normalize` / `IsValid` / `All`，对齐 `WarehouseTypes` 风格。
- `MesSupplier.Category` 加列 + `EnsureCompatibleSchema` 自愈（存量库 `ALTER TABLE mes_supplier ADD COLUMN Category TEXT NULL`）。
- 落点：`MesDbSeeder.SeedCompanyProfileSuppliers`。

---

## 6. 下游经销体系 → CRM CrmCustomer（新增 CustomerType 字段）

| CustomerCode | 名称 | CustomerType | 来源渠道 | 业务模式 |
|---|---|---|---|---|
| `CUS-EY-001` | 潮玩 collections 直营客户 | `customer` | 企微私域 | `custom` 定制 |
| `CUS-EY-002` | 星潮文创零售 | `customer` | 1688 | `bulk` 批量 |
| `CUS-EY-003` | 华东潮玩代理商 | `agent` | 百度 | `agency` 代理 |
| `CUS-EY-004` | 华南潮玩代理商 | `agent` | 百度 | `agency` 代理 |
| `CUS-EY-005` | 潮玩加盟·杭州店 | `franchisee` | 抖音 | `franchise` 加盟 |
| `CUS-EY-006` | 潮玩加盟·成都店 | `franchisee` | 抖音 | `franchise` 加盟 |

- 常量类 `CustomerTypes`（customer/agent/franchisee）、`LeadSources`（来源渠道）、`CustomerBusinessModels`（custom/bulk/franchise/agency）、`LeadStages`（new/contacted/qualified/converted/lost），均在 `OctopusCommon/Seeding`。
- `CrmCustomer` 加 `CustomerType` / `SourceChannel` / `BusinessModel` 三列 + `EnsurePortalSchema` 自愈。
- 落点：`CrmDbSeeder.SeedCompanyProfileCustomers`。

---

## 7. 线索/潜客体系 → CRM CrmLead（独立实体）

> 用户口述：百度加盟代理、抖音加盟带来"网络大量潜客"（未成交）；企微私域为小批量定制，1688 为批量采购客户。
> 潜客尚未成为正式客户，用独立 `CrmLead` 实体承载，转化时一键生成正式客户并回写 `ConvertedCustomerId`。

| LeadCode | 名称 | 来源 | 业务模式 | 阶段 |
|---|---|---|---|---|
| `LED-EY-001` | 百度·潮玩加盟意向-北京 | 百度 | franchise | new |
| `LED-EY-002` | 百度·潮玩代理意向-上海 | 百度 | agency | contacted |
| `LED-EY-003` | 百度·潮玩加盟意向-广州 | 百度 | franchise | qualified |
| `LED-EY-004` | 抖音·加盟咨询-成都 | 抖音 | franchise | new |
| `LED-EY-005` | 抖音·加盟咨询-武汉 | 抖音 | franchise | contacted |
| `LED-EY-006` | 企微私域·手办小批量定制 | 企微私域 | custom | qualified |
| `LED-EY-007` | 1688·批量采购询价-义乌 | 1688 | bulk | contacted |

- 新表 `crm_lead`（存量库 `EnsurePortalSchema` 里 `CREATE TABLE IF NOT EXISTS`）。
- `LeadService.ConvertAsync`：按业务模式映射客户类型（加盟→franchisee / 代理→agent / 其余→customer），带入来源渠道与业务模式，幂等（已转化不重复建客户）。
- API：`/api/lead`（列表/新建/阶段推进/转化），前端"线索管理"页（`/lead`）。
- 落点：`CrmDbSeeder.SeedCompanyProfileLeads`。

---

## 8. 产品 BOM → 采购 → 入库（Mock 数据，2026-12-16 补）

> 第三批"产供销一条龙"的**产**与**供**前置资料。以下为基于既有三款成品与五家供应商生成的合理 Mock 值，
> 用户后续可只改数字/物料名，不改编号与业务键。C# 契约见 `DemoCompanyProfile.cs` 同名节。

### 8.1 BOM 物料主数据（PLM `plm_material`，ID 段 9301+）

| 物料编码 | 名称 | 品类 | 单位 | 规格 | 供应商 |
|---|---|---|---|---|---|
| `MAT-EY-001` | 盲盒公仔白胚 | semi_finished | 只 | PVC 未上色 8cm | SUP-EY-003 |
| `MAT-EY-002` | 鸣潮联名彩盒 | packaging | 个 | 120×90×60mm | SUP-EY-001 |
| `MAT-EY-003` | 鸣潮联名贴纸 | sticker | 张 | 热敏不干胶 50×50mm | SUP-EY-005 |
| `MAT-EY-004` | 霹雳赛车白胚 | semi_finished | 辆 | 合金 1:64 未喷漆 | SUP-EY-004 |
| `MAT-EY-005` | 赛车吸塑包装 | packaging | 套 | PET 吸塑+卡纸 | SUP-EY-002 |
| `MAT-EY-006` | 童趣系列贴纸 | sticker | 张 | 铜版纸不干胶 30×30mm | SUP-EY-005 |
| `MAT-EY-007` | 艾莎公主玩偶白胚 | semi_finished | 只 | 毛绒填充 25cm | SUP-EY-003 |
| `MAT-EY-008` | 玩偶开窗礼品盒 | packaging | 个 | 220×160×80mm | SUP-EY-002 |

### 8.1.1 半成品产品（PLM `plm_product`，ID 段 9101+，2026-12-17 补）

> 主流 ERP 把成品、半成品统一为"物料/产品"，靠 `ItemType` 字段区分，BOM 自关联——
> 半成品既是成品 BOM 的子项，又能作为下层 BOM 的父项。为此把 3 种 `semi_finished` 白胚
> 提升为 plm_product 的半成品产品，`SkuCode = MaterialCode` 与物料表一一关联；物料表身份保留供采购/BOM 引用。

| 半成品产品 SKU(=物料编码) | 名称 | 单位 | 成本价 | ProductId | ItemType |
|---|---|---|---|---|---|
| `MAT-EY-001` | 盲盒公仔白胚（半成品） | 只 | ¥8.00 | 9101 | semi_finished |
| `MAT-EY-004` | 霹雳赛车白胚（半成品） | 辆 | ¥12.00 | 9102 | semi_finished |
| `MAT-EY-007` | 艾莎公主玩偶白胚（半成品） | 只 | ¥12.00 | 9103 | semi_finished |

> 三款在售成品 `ItemType=finished`（9001-9003）。产品列表可按成品/半成品筛选，产品名带类型标签。
> 半成品售价 0（不直接对外销售）。现有 BOM 仅一层（白胚为外购半成品，无下层 BOM），
> 表结构已支持父项通用化——未来白胚转自制时直接给它挂制造版本即可，无需改表。

### 8.2 成品 BOM 与工序（PLM `plm_manufacturing_version` 等，版本 V1.0 / 状态 released）

| 成品 SKU | BOM 明细（用量 / 损耗） | 工序 |
|---|---|---|
| `MC-FRXX-LM-054-A` 鸣潮联名盲盒 | 001 白胚 ×1/3%；002 彩盒 ×1/2%；003 贴纸 ×2/1% | 注塑成型→上色喷涂→公仔组装→装盒贴标 |
| `TQ-ETWJ-QC-044-1` 霹雳赛车 | 004 白胚 ×1/3%；005 吸塑 ×1/2%；006 贴纸 ×1/1% | 车模压铸→喷漆→车轮组装→吸塑包装 |
| `TQ-ETWJ-WO-014-1` 艾莎玩偶 | 007 白胚 ×1/4%；008 礼盒 ×1/2%；006 贴纸 ×1/1% | 毛绒裁片→填充缝制→着装整形→装盒贴标 |

### 8.3 采购单（MES `mes_purchase_order` / `mes_purchase_item`，ID 段 9401+）

| 采购单 | 供应商 | 明细（数量 × 单价） | 金额 | 状态 | 预计交货 |
|---|---|---|---|---|---|
| `PO-EY-001` | SUP-EY-001 彩印包装 | 彩盒 600 × 1.5 | ¥900.00 | approved | 2026-12-20 |
| `PO-EY-002` | SUP-EY-002 礼盒制品 | 吸塑 400 × 2.2；礼盒 400 × 3.0 | ¥2,080.00 | approved | 2026-12-20 |
| `PO-EY-003` | SUP-EY-003 潮玩半成品 | 盲盒白胚 600 × 8.0；玩偶白胚 400 × 12.0 | ¥9,600.00 | approved | 2026-12-22 |
| `PO-EY-004` | SUP-EY-004 义乌配件 | 赛车白胚 400 × 15.0 | ¥6,000.00 | approved | 2026-12-22 |
| `PO-EY-005` | SUP-EY-005 贴纸工艺 | 联名贴纸 600 × 0.3；童趣贴纸 800 × 0.25 | ¥380.00 | approved | 2026-12-24 |
| `PO-EY-006` | SUP-EY-005 贴纸工艺 | 联名贴纸 600 × 0.3（追加备料） | ¥180.00 | approved | 2026-12-26 |

合计 **¥20,140.00**。数量按三款成品各 400–600 套的备料规模估算，覆盖 SRC-03 郭志业 500 只定制单。
`PO-EY-006` 为 2026-12-16 补：盲盒 BOM 每只用联名贴纸 2 张，首批 600 张不足以覆盖 500 只 × 2 张 × 1% 损耗（需 1,010 张），故追加一张补料单保证生产齐套。

### 8.4 WMS 入库单（`wms_inbound_order` / `wms_inbound_item`，ID 段 9501+）

- 每张 approved 采购单对应一张 `InboundType=purchase` 入库单：`IN-EY-001` ~ `IN-EY-006`。
- 跨库关联：`WmsInboundOrder.MesPurchaseOrderId = PurchaseIdFor(采购单号)`（固定 ID，无需跨库查询）；
  MES 侧 `MesPurchaseOrder.WmsInboundOrderId = InboundIdFor(采购单号)`（回写闭环）。
- 仓库使用既有 `WH-003 原材料仓`；明细数量=采购数量，金额不入库（WMS 只管数量）。
- 幂等 marker：PLM 物料=MaterialCode；制造版本=(ProductId, Version)；采购单=PurchaseCode；入库单=InboundCode。

### 8.5 销售订单（OMS）与出库单（WMS，2026-12-16 补）

原因：前几轮种子只覆盖"产/供"，订单管理页读的是 `octopus_oms.db` 的 `oms_order`，数据从未进入 OMS，故页面看不到李四业务。本轮补齐两笔成交单。

| 平台单号（ExternalOrderNo） | 店铺 | 客户 | SKU | 数量 | 单价 | 金额 | 状态 | CRM 合同 |
|---|---|---|---|---|---|---|---|---|
| `EY-LS-CUSTOM-001` | EY-ALI-01 阿里店01 | 淘乐乐淘宝店铺 / 郭志业 | MC-FRXX-LM-054-A | 500 | 68 | ¥34,000 | paid | HT-LS-001（Id=7） |
| `EY-LS-SUB-QC-001` | EY-WECHAT 企微私域店 | 福州天成超市 / 李百诚 | TQ-ETWJ-QC-044-1 | 100 | 45 | ¥4,500 | paid | HT-LS-003（Id=8） |
| `EY-LS-SUB-WO-001` | EY-WECHAT 企微私域店 | 福州天成超市 / 李百诚 | TQ-ETWJ-WO-014-1 | 100 | 52 | ¥5,200 | paid | HT-LS-003（Id=8） |

- 三张成交订单各配一张 WMS 销售出库单（固定 OutboundId 9701~9703，WH-001 华南主仓，状态 pending）：
  `OUT-LS-001` 郭志业 500 只（计划 2027-01-21）、`OUT-LS-002`/`OUT-LS-003` 李百诚各 100（计划 2027-01-16）。
- 林美轩询盘未成交，继续只留在 CRM，不生成 OMS 订单。
- 契约新增店铺 `EY-WECHAT`（渠道 WECHAT_PRIVATE），供李百诚月度订单归属。
- 固定 ID 段：OMS OrderId 9601+；WMS OutboundId 9701+；CRM 合同 ID 由 `CrmContractIdFor(合同号)` 固定（跨库无法查询）。
- 幂等 marker：OMS=ExternalOrderNo；WMS=OutboundCode。固定 ID 被占用时自动回退自增。

### 8.5.1 生产流程（MES 工单 + 报工 → WMS 完工入库，2026-12-16 补）

原因：前几轮只补了"产/供/销/财"，生产环节（工单、工序报工、完工入库）无数据，端到端链路在"生产"处断开。本轮按合理 Mock 补齐，产量与已成交订单一致。

**生产工单（MES `mes_work_order` / `mes_work_order_process`，ID 段 9801+）**

| 工单 | 成品 | 计划数 | 车间 | 计划起止 | 实际起止 | 状态 | 完工数 | 排程偏差 |
|---|---|---|---|---|---|---|---|---|
| `WO-EY-001` | MC-FRXX-LM-054-A 盲盒 | 500 只 | 一号车间 | 12-28 ~ 01-15 | 12-28 ~ 01-14 | completed | 500 | 提前 1 天 |
| `WO-EY-002` | TQ-ETWJ-QC-044-1 霹雳赛车 | 100 辆 | 二号车间 | 12-28 ~ 01-05 | 12-28 ~ 01-05 | completed | 100 | 按期 |
| `WO-EY-003` | TQ-ETWJ-WO-014-1 艾莎玩偶 | 100 只 | 二号车间 | 12-28 ~ 01-08 | 12-29 ~ 01-09 | completed | 100 | 逾期 1 天 |

- 工序按 8.2 的工艺路线展开（4 道/工单），工作中心由工序能力映射（成型/涂装/组装/包装/裁片/缝制车间）。
- 每道工序带报工结果：实际节拍、合格/不良/返工数、停机分钟与原因、操作工（Mock 姓名，无 UMC 账号）。
- 末道工序合格数 = 工单完工数 = 完工入库数（口径一致）。
- 工单自动计算 `LeadTimeHr`（实际生产周期）与 `ScheduleVarianceHr`（排程偏差，正=逾期）。
- 工序起止时间按标准工时占比在工单实际周期内分摊，便于看板观察工序推进。

**完工入库（WMS `wms_inbound_order`，ID 段 9901+）**

- 每张 completed 工单一张 `InboundType=production` 入库单：`IN-PRD-EY-001` ~ `IN-PRD-EY-003`。
- 跨库关联：`WmsInboundOrder.MesWorkOrderId = WorkOrderIdFor(工单号)`；仓库用成品仓 `WH-001`；
  `ReceivedQty = 工单完工数`，`ReceivedAt = 工单实际完工日`。
- 幂等 marker：工单=WorkOrderCode；完工入库=InboundCode。

**物料齐套约束（契约 helper）**

- `MaterialRequirementFor(sku, material, qty)` / `TotalMaterialRequirement(material)` / `TotalMaterialPurchased(material)` / `IsMaterialKitComplete(material)`。
- 契约级测试断言"累计采购量 ≥ 全部工单需求量（含损耗）"，保证生产数据自洽（`PO-EY-006` 即由此约束推导出的追加备料）。

### 8.6 财务记账（FIN，2026-12-16 补）

原因：FIN 凭证库原本只有期初凭证、`SIM-` 通用模拟与跨境 `CBV-` 凭证，易潮玩业务从未在 FIN 记账（与 OMS 同源：各模块独立库、seeder 直写库不触发审批回调）。本轮按真实业务日期把销售应收与采购应付落账。

**新增会计期间**（`fin_period`，按 PeriodCode 幂等，均 open）：`2026-12`、`2027-01`。

**销售应收**（`fin_ar_invoice` / `fin_ar_receipt`）：
| 发票号 | 客户 | 金额 | 已收 | 状态 | 回链合同 | 收入确认日 |
|---|---|---|---|---|---|---|
| `AR-LS-001` | 淘乐乐淘宝店铺 / 郭志业 | ¥34,000（500×68） | ¥30,000 定金 | partial | HT-LS-001（Id=7） | 2027-01-21 出库 |
| `AR-LS-003` | 福州天成超市 / 李百诚 | ¥9,700（4,500+5,200） | ¥9,700 | closed | HT-LS-003（Id=8） | 2026-12-01 |

- 收款单：`RCP-LS-001`（郭志业定金 3 万 / 2026-12-16）、`RCP-LS-003`（李百诚 9,700 / 2026-12-01，OMS 订单 paid）。

**采购应付**（`fin_ap_invoice` / `fin_ap_payment`）：5 张 `AP-EY-001..005`，金额取 `PurchaseAmount(PO)`，回链 `MesPurchaseOrderId=9401..9405`。结算 Mock：3 张全额付（closed）、2 张付 50%（PO-EY-003/005，partial）。

**凭证**（`fin_voucher` + `fin_voucher_entry`，共 14 张，全部借贷平衡 / posted）：口径对齐 `ArService`/`ApService`——
- 收入确认：借 1122 应收 / 贷 6001 收入
- 收款：借 1002 银行 / 贷 1122 应收
- 采购入库：借 1405 库存商品 / 贷 2202 应付
- 付款：借 2202 应付 / 贷 1002 银行（付款服务本身不生成凭证，种子补记以保证复式平衡）

- 契约新增：`FinanceDocs`（发票号/收款号/Source 常量）、`FinancePeriods`、`LiSiAmount(平台单号)`、`ApInvoiceNoFor(PO)`。
- 幂等 marker：期间=PeriodCode；应收/应付发票=InvoiceNo；收付款=BankReference；凭证=SourceRef。

### 8.7 成本核算与角色化 BI（FIN，2026-12-16 补）

原因：FIN 原先只有组织 + 利润中心两个维度，无法回答"哪个业务员/客户/产品赚钱"；成本是拍脑袋填的（契约 `Products.Cost` 28/18/22 与 BOM 卷积严重不符）。本轮补业务维度与真实成本核算，规划见 [FIN_SYSTEM_PLAN.md](../plans/FIN_SYSTEM_PLAN.md)。

**业务维度**（`fin_voucher_entry` 新增 5 列，均可空，null = 未分配）：

| 列 | 关联 | 固定 ID 来源 |
|---|---|---|
| `CustomerId` | CRM `crm_customer` | `CrmCustomerIdFor(code)`：CUS-LS-001→30、002→31、003→32 |
| `SalesRepId` | UMC `sys_user` | `SalesRepLiSiUserId = 3` |
| `ProductId` | PLM `plm_product` | `ProductIdFor(sku)`：9001/9002/9003 |
| `ChannelId` | OMS `oms_channel` | `OmsChannelIdFor(code)`：ALIBABA→9、WECHAT_PRIVATE→12 |
| `ContractId` | CRM `crm_contract` | `CrmContractIdFor(code)`：HT-LS-001→7、HT-LS-003→8 |

- 会计约束：已过账凭证不拆分分录。李百诚一张应收含两款产品，其收入分录 `ProductId` 留空，BI 归为"混合订单"。
- 存量库自愈：FIN 用 `EnsureCreated`（只对不存在的库建表），故启动时显式补表（`EnsureTablesExist`）+ 补列（`EnsureCompatibleSchema`），幂等可重复执行。

**成本核算**（`fin_cost_object` / `fin_product_cost` / `fin_cost_component`）：

```
直接材料 = Σ( BOM 用量 × (1 + 损耗率) × 物料最新采购单价 )
直接人工 = Σ( 工序标准工时秒 ) × 人工小时费率 ÷ 3600     ← 先乘后除，避免精度截断
制造费用 = Σ( 工序标准工时秒 ) × 制造费用率 ÷ 3600
标准成本 = 直接材料 + 直接人工 + 制造费用
```

参数（Mock，可改）：人工小时费率 `¥30/h`、制造费用率 `¥60/工时`、成本版本 `V1.0`。

| 产品 | 直接材料 | 直接人工 | 制造费用 | **标准成本** | 售价 | 毛利率 |
|---|---|---|---|---|---|---|
| 鸣潮联名盲盒 | 10.38 | 1.29 | 2.58 | **14.25** | 68 | 79.0% |
| 童趣·霹雳赛车 | 17.95 | 1.11 | 2.22 | **21.28** | 45 | 52.7% |
| 童趣·艾莎玩偶 | 15.79 | 1.38 | 2.75 | **19.92** | 52 | 61.7% |

- 口径唯一：卷积实现在契约 `ProductStandardCost(sku)`，FIN 种子与测试都调用它，不重复实现。
- COGS 结转：出库时借 6401 / 贷 1405，金额 = 数量 × 标准成本，分录带完整业务维度。已落地 `COGS-LS-001`（郭志业 500 只，¥7,125，2027-01-21）、`COGS-LS-003`（李百诚两款各 100 只，¥4,120，2026-12-01，按订单拆两条分录）。
- 幂等 marker：成本对象=ObjectCode；产品成本=(ObjectId, Version)；明细=(CostId, CostElement, RefCode)；COGS 凭证=SourceRef。

**FIN 角色镜像**（`fin_user_role`，支撑角色化 BI 数据视角）：

| UMC 用户 | FIN 角色 | 看板 |
|---|---|---|
| admin(1) / zhangsan(2) / yiyi_admin(510) | `ceo` | 总裁：营收/毛利/净利/现金/应收应付 + 四维排行 |
| lisi(3) | `sales` | 业务员：仅本人业绩与回款（服务端强制过滤） |
| editor(5) | `accountant` | 会计：待过账/期间/试算平衡/异常预警 |

- 角色是数据视角，不是权限放大器；`sales` 只拿到 `fin:bi:sales`，数据范围由服务端按当前登录用户强制过滤，不接受前端传参。
- 权限接入：覆写 `FinPermissionService.GetLocalRolesAsync` 查镜像表，判定链路沿用 `SystemPermissionService` 不变。

### 8.8 演示账号与权限（UMC，2026-12-16 补，2026-12-20/21 增补）

可登录账号由 `UMC DbSeeder.SeedYiYouAccounts` 幂等落地（重启 UMC 服务生效），统一密码 `Admin@123`：

| 账号 | UserId | UMC 角色 | DataScope | 数据范围 | 说明 |
|---|---|---|---|---|---|
| `yiyi_admin` | 510 | `yiyi_admin`(RoleId=10) | 2 本部门及子部门 | 易尤集团部门树 500/501-507 | 易尤集团租户管理员；功能权限齐全（授全部 UMC + 业务菜单），但 RoleKey 非 `admin`，不拿 `*:*:*` 通配，看不到章鱼科技(1)/海星科技(9) |
| `lisi` | 3 | 追加 `yiyi_sales`(RoleId=11) | 4 仅本人 | 业务员菜单（CRM/OMS/OA） | 复用既有账号（全链路数据引用 UserId=3，不可新建替代）；保留原 common+editor 角色不动，既有数据范围/权限测试语义不变 |
| `limei` | 511 | `yiyi_buyer`(RoleId=12) | 4 仅本人 | MES 采购工作台菜单 | 采购员李梅（YE-34）；`/buyer-workbench` + RFQ/模具/IQC/绩效页 |
| `huangjianwei` | 512 | `yiyi_mc`(RoleId=13) | 4 仅本人 | MES MC 物控工作台菜单 | 物控黄建伟（YE-34）；`/mc-workbench` + MRP 缺口/在途/预警 |
| `caiming` | 513 | `yiyi_warehouse`(RoleId=14) | 4 仅本人 | WMS 生产仓菜单（白名单最小授权） | 仓库主管蔡明（YE-35）；`/production-board` + 五作业页 + 只读 `/home`/`/inventory`/`/stock-ledger`；写权限码 `wms:production:manage`；挂供应链部门(506) |

设计要点：
- **租户管理员不是全局超管**：`RoleKey=yiyi_admin` 使 `DataScopeService`/`UserPermissionResolver` 的 `admin` 分支不触发；归属 DeptId=500 + DataScope=2，展开后恰好覆盖易尤集团整棵树。
- **权限齐全但不通配**：逐个授权全部菜单（含新上线系统由每次启动补齐），拿到 `system:user:list`、`fin:voucher:read`、`wms:inbound:manage` 等具体权限码；FIN 侧经 `fin_user_role` 镜像获得 `ceo` 经营全貌视角。
- **李四不新建、不移除旧角色**：新建会导致 CRM/OMS/FIN 历史数据断链；移除 editor 会破坏既有 `DataScopeTests`（lisi common+editor → 本部门=2 人）。业务员隔离在 FIN 由 `sales` 视角 + 服务端 SalesRepId 过滤强制，与 UMC DataScope 无关。
- 幂等 marker：角色按 `RoleKey`、用户按 `UserName`、关联按 (UserId,RoleId)/(UserId,DeptId)/(RoleId,MenuId) 判重；固定 ID 被占用时回退自增。

### 8.9 周期性跟进提醒（CRM `crm_follow_up_reminder`，2026-12-17 补）

销售工作台（见 `SALES_WORKBENCH_PLAN.md`）"本月待办"数据源。全部归属李四（AssignedTo=3），按 `ReminderCode` 幂等落地，重启 CRM 服务生效。

| 编号段 | 提醒 | 触发日 | 动作 | 客户 |
|---|---|---|---|---|
| `RM-LS-001/002` | 李百诚月度订购两款童趣 SKU | 每月 23 日 | 主动询问缺货并确认下月订货量（契约 `RestockReminderAction`） | CUS-LS-003 福州天成超市（李百诚） |
| `RM-EY-001` | 淘宝店铺补货跟进 | 每月 18 日 | 询问淘宝店铺下月补货计划 | CUS-LS-001 淘乐乐淘宝店铺（郭志业） |
| `RM-EY-002` | 定制打样跟进 | 每月 25 日 | 跟进批量定制打样进度并确认下单意向 | CUS-LS-002 天使美贸易公司（林美轩） |
| `RM-EY-003` | 文创零售补货跟进 | 每月 28 日 | 询问星潮文创零售月末补货需求 | CUS-EY-002 星潮文创零售 |

契约定义 `DemoCompanyProfile.AdditionalReminders`（RM-EY- 三条），由 `CrmDbSeeder.SeedAdditionalReminders` 幂等播种；`AssignedTo`/`CreatedBy` 取契约值，客户按 `CustomerCode` 取已播种记录保证外键完整。到期/逾期/本月完成由服务端 `FollowUpReminderService` 按 `DayOfMonth` + `LastDoneMonth` 计算；业务员仅见本人 `AssignedTo` 提醒，admin/租户管理员可看全量或指定负责人。

### 8.10 客户治理：归属、生命周期、隐私与公海（2026-12-17 补）

方案见 `CRM_CUSTOMER_GOVERNANCE_PLAN.md`。`crm_customer` 新增 `OwnerUserId`/`OwnerDeptId`/`OwnershipType`/`LifecycleStage`/`PrivacyLevel`/`ProtectionUntil`/`LastFollowUpAt`，旧库由 `CrmDbSeeder.EnsurePortalSchema` 列级自愈；新表 `crm_customer_access_log`（敏感操作审计）与 `crm_customer_follow_up`（系统内跟进留痕）同样在自愈流程中建表。

| 客户编码 | 客户 | 业务类型 | 生命周期 | 归属 | 隐私 | 保护期 |
|---|---|---|---|---|---|---|
| CUS-LS-001 | 淘乐乐淘宝店铺（郭志业） | customer | won（成交） | 李四专属（DeptId=507） | restricted | 30 天 |
| CUS-LS-002 | 天使美贸易公司（林美轩） | franchisee | qualified（潜客） | 李四专属（DeptId=507） | restricted | 60 天 |
| CUS-LS-003 | 福州天成超市（李百诚） | customer | won（成交） | 李四专属（DeptId=507） | restricted | 30 天 |

- 李四三客户由 `DemoCompanyProfile.LiSiCustomerGovernance` 定义，`CrmDbSeeder.SeedCustomerGovernance` 幂等回填；只处理"无负责人且仍为默认 private"的客户，领取/退回/改归属后不再覆盖。
- 其余客户（`CUS-EY-*`、`CUS-20260101-*`、`CUS-GARM-*`）初始化为**公海**（`OwnerUserId=null`、`LifecycleStage=pool`），业务员可查重、可领取；`LED-EY-*` 线索仍在 `crm_lead`，不进客户列表。
- 业务员的客户列表=本人专属 + 公海 + 公司客户；他人 private 详情页、编辑、删除均 404。查重接口 `/api/customer/duplicate-check` 只返回编码、名称、负责人/部门提示，不返回电话、地址。
- 联系方式默认脱敏（`130****9432`），明文必须走 `POST /api/customer/{id}/contact/{contactId}/reveal` 且理由必填，逐次写入审计日志；管理员可用 `/api/customer/{id}/access-logs` 查看。
- 跟进必须经 `POST /api/customer/{id}/follow-ups` 留痕，才更新 `LastFollowUpAt`；保护期到期且无有效跟进自动回池。保护期按客户类型：customer 30 天 / franchisee 60 天 / agent 90 天。

### 8.11 生产仓五大环节（WMS，2026-12-21 补，YE-35 / SRC-11）

仓库主管**蔡明**（`caiming`/513）一天的五大环节演示数据。契约 `DemoCompanyProfile.ProductionWarehouse`，由 `WmsDbSeeder.SeedCaiMingProductionWarehouse` 幂等落地（重启 WMS 服务生效），业务键判重、重复启动不产生脏数据。**关键不变量：主仓 available 库存只分配库位不减数量，三款工单齐套率恒为 1**；线边/待检/退料分别走 `in_production`/`inspect`/`return` 态（均不计齐套）。

**仓库与库位**：

| 仓库 | 类型 | 库位 | 用途 |
|---|---|---|---|
| `WH-003` 生产主仓 | general | RCV-01 / QC-01 / A-01-01(A类) / A-01-02(B类) / A-01-03(C类) / B-01-01(余料专属) / RTN-01(待退料) / DFC-01(不良品) | 收货暂存/质检/ABC 存储/余料/退料/不良 |
| `WH-EY-LS` 易潮玩线边仓 | line_side | LS-IN(车间接收位) / LS-01(注塑) / LS-02(组装) / LS-03(包装) | 齐套发料所有权转移落点 + 工位拉动补料 |

主仓物料按 ABC 分配库位：A 位 MAT-EY-001/004/007（半成品白胚快动）、B 位 002/005/008（包装中动）、C 位 003/006（贴纸慢动）。

**线边 min/max 规则与初始存量**（in_production）：

| 工位 | 物料 | Min | Max | 触发方式 | 初始存量 |
|---|---|---|---|---|---|
| LS-01 注塑 | MAT-EY-001 | 50 | 200 | two_bin 双箱法 | 30（低于 Min，已生成 JIT-CM-001 补 170） |
| LS-02 组装 | MAT-EY-002 | 40 | 160 | kanban 电子看板 | 120 |
| LS-03 包装 | MAT-EY-003 | 100 | 400 | two_bin 双箱法 | 350 |

**五大环节单据快照**（CM- 段，独立于既有链路）：

| 环节 | 单据 | 内容 |
|---|---|---|
| ①收货上架 | `ASN-CM-001` / `IN-CM-001` / `IN-CM-002` / `IQC-CM-001/002` / `PT-CM-001` | MAT-EY-001 短装 180/200（差异留证索赔）+ MAT-EY-002 全收 150；待检 inspect 库存；退料回库上架任务（MAT-EY-006 10.1 RTN-01→A-01-03，return→available） |
| ②齐套发料 | `WV-CM-001`（投料单 `TL-CM-001`） | WO-EY-002 波次已交接（handed_over）；LS-IN 在制 MAT-EY-004=5.3（超耗未退） |
| ③线边补料 | `JIT-CM-001` | LS-01 低于触发线自动生成，pending 待配送 |
| ④退料余料 | `RT-CM-001` / `RM-EY-000001` | WO-EY-002 完工 90 退料（receiving）：MAT-EY-004 退 5 超耗 −5.3 待车间说明 / MAT-EY-005 退 10.2 其中余料 2 / MAT-EY-006 退 10.1；余料 MAT-EY-005 吸塑裁切余料 2 套赋码入 B-01-01（独立台账不占可用库存，波次优先预占）；RTN-01 return 态 5/8.2/10.1 |
| ⑤循环盘点 | `CC-CM-000` / `ADJ-CM-000` / `CC-CM-001` | 昨日 A 类已闭环（MAT-EY-004 −1 漏出库关联 OUT-LS-001，调整单 applied 快照）；今日 A 类差异待确认（MAT-EY-004 −2）→ 同物料连续差异预警 |

**权限与菜单**：写端点统一 `[RequirePermission("wms:production:manage")]`，读端点全员开放（仅登录）；`yiyi_warehouse` 角色映射 WMS Operator 权限集。UMC `BusinessMenuSeeder` 生产仓菜单组 20111 + 菜单 21101-21106（/production-board、/putaway、/production-picking、/line-side、/material-return、/cycle-count）+ 按钮 22101（wms:production:manage）；蔡明按岗位白名单最小授权（先清旧 WMS 授权再增量补）。

**库存流水口径**：所有增减经 `StockLedgerService.AdjustAsync` 留痕（wms_bonded_ledger），refType 分别为 `PUTAWAY`/`PROD_ISSUE`/`JIT_REPLEN`/`MAT_RETURN`/`STOCK_ADJUST`。

### 8.12 OA 办公联动（2026-12-22 补，YE-36）

易尤案例人员在 OA 系统的落点，由 `OaDbSeeder.SeedYiYouOaCases` 幂等补种（重启 OA 服务生效），**不碰既有章鱼科技(1)/海星科技(9)演示数据**。

| 数据 | 内容 |
|---|---|
| 组织树 | 复用 `DemoCompanyProfile.Departments` 500-507（易尤集团/易潮玩/研发/电商/供应链/渠道），OA `oa_dept` 与 UMC 部门 ID 对齐 |
| 同步用户 | `yiyi_admin`(510)→`yiyi_oa_admin`（全量权限）；`limei`(511)/`huangjianwei`(512)/`caiming`(513)→`yiyi_oa_user`（日常权限）；李四(3) 沿用既有 `oa_user` 角色，仅追加渠道经销部(507) 岗位 |
| 角色隔离 | 易尤人员用**专属 OA 角色**而非 `oa_admin`/`oa_user`，避免 `RoleStrategy`/`DeptLeaderStrategy` 按旧角色解析审批人时混入易尤人员（既有会签票数契约：oa_user 仅张三+李四）；`wf_definition` 仍为 4 个 |
| 员工花名册 | 5 条在职档案（含李四），Status=active，UmcUserId 关联同步用户 |
| 审批案例 | 李梅盲盒三家比价定标（RFQ-20261220-001）、黄建伟模具摊销报销、蔡明生产仓盘点补卡（CC-CM-001）；旧审批中心按 Title 判重 + 图流程引擎按 BusinessKey（`yiyi:*`）判重 |
| 公告 | 三条（生产仓作业规范 / 盲盒定标通报 / 超耗与连续差异闭环要求），Source=yiyi，NoticeId 自增避开测试引用的 3/4 |
| 考勤 | 固定日期 2026-12-17/18/21 工作日（与 YE-34/35 时间线一致），按 (UmcUserId, Date) 唯一索引判重；蔡明走早班(2) |
| 会议 | 易潮玩潮玩展厅 / 供应链调度室两间会议室 + 盲盒定标评审会 / 生产仓日终复盘会两场预订 |

**幂等与存量纠偏**：所有写入按业务键（DeptId / UserName / (UmcUserId,DeptId) / Title / BusinessKey / (UmcUserId,Date) / 会议室 Name）判重，重复启动不产生重复数据；开发库若被测试残留误占 511-513 的 UmcUserId，种子先将其让位为负值再落真实账号（不改残留业务数据）。

---

## 9. 落地顺序与验收

1. `OctopusCommon`：`DemoCompanyProfile.cs`（组织/渠道/供应商/客户清单 + 类型常量）— 本文件的数据化。
2. UMC → MES → CRM → OMS：各自加字段/常量/种子方法。
3. 各模块全量测试绿；新增针对性测试校验业务键存在、类型值正确、幂等（跑两次 seeder 不重复）。
4. 只 commit 不 push（延续约定）。

**验收方式**：服务启动后可见——
- UMC 系统管理 → 部门树：易尤集团 → 易潮玩子树；
- MES 供应商列表：5 家带品类；CRM 客户列表：6 家带客户类型/来源渠道/业务模式；
- CRM 线索管理（`/lead`）：7 条潜客线索，可推进阶段、一键转为客户；
- OMS 渠道/店铺：阿里 5 店 + 抖音定制号 + 百家号 + 企微私域 + 海外 5 店。
- PLM 物料库：8 条包装/半成品/贴纸物料；三款成品各有 V1.0 制造版本（BOM 明细 + 4 道工序）。
- MES 采购单：6 张 `PO-EY-*`，每家易潮玩供应商至少一张，审批通过并关联入库单。
- WMS 采购入库：6 张 `IN-EY-*`，`MesPurchaseOrderId` 反查得到对应采购单，链路闭环。
- OMS 订单管理（`/orders`）：3 张 `EY-LS-*` 订单可见，回链 CRM 合同号。
- MES 工单管理（`/workorder`）：3 张 `WO-EY-*` 工单，含 4 道工序报工（合格/不良/返工/停机/操作工）。
- WMS 完工入库：3 张 `IN-PRD-EY-*`，`MesWorkOrderId` 反查得到对应工单。
- WMS 销售出库：`OUT-LS-001/002/003` 待出库，`OmsOrderId` 反查到对应订单。
- WMS 生产仓（YE-35，重启 WMS + UMC 生效）：蔡明(`caiming`/Admin@123)登录 WMS 见「生产仓」菜单组——`/production-board` 看板一屏五步待办/齐套绿灯/线边水位/超耗/盘点差异/连续差异预警；`/putaway` 扫错库位报警拦截、扫对转可用；`/production-picking` 齐套看板 + 波次释放/扫码/交接（漏扫不放行）；`/line-side` JIT-CM-001 配送（主库扣线边增）；`/material-return` RT-CM-001 超耗必填原因闭环 + 余料台账 RM-EY-000001；`/cycle-count` CC-CM-001 差异确认生成调整单过账闭环。
- OA 办公联动（YE-36，重启 OA 生效）：OA 通讯录部门树见三家公司（章鱼科技/海星科技/**易尤集团**），易尤集团下有易潮玩→研发/电商(国内+海外)/供应链/渠道；同步用户列表见 `yiyi_admin`/`limei`/`huangjianwei`/`caiming` 与李四岗位归属；花名册 5 条在职档案；三条公告（生产仓作业规范/盲盒定标/超耗闭环）；审批待办含盲盒定标、模具摊销、盘点补卡；考勤近三工作日、两间易尤会议室与两场案例会议。
