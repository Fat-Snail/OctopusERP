# 易尤集团 · 易潮玩 — ERP 全流程模拟需求规格文档

> **文档性质**：基于用户口述资料整理的可追踪需求文档（需求来源逐条留痕，状态可持续更新）。
> **配套文档**：数据契约见 [DEMO_COMPANY_PROFILE.md](DEMO_COMPANY_PROFILE.md)（单一真相源）；既有功能缺口见 [FEATURE_GAPS.md](FEATURE_GAPS.md)。
> **创建日期**：2026-12-15
> **状态口径**：✅ 已实现并测试通过 ｜ 🟡 部分实现（表/字段在，但非易潮玩业务数据）｜ ⬜ 待补充资料 / 待实现
> **工作量口径**：S（半天～1 天）/ M（2～5 天）/ L（1～2 周）/ XL（独立排期），沿用 FEATURE_GAPS.md 的相对规模定义。

---

## 1. 项目背景与目标

用户希望以**易尤集团**（旗下**易潮玩**子公司）为原型，在 OctopusERP 中模拟一家"产供销一条龙"的大型综合潮玩公司的完整 ERP 运转过程，并据此逐步发现系统缺口、迭代改善。

- **母公司**：易尤集团
- **子公司**：易潮玩 — 负责潮玩品类研发与销售
- **业务形态**：上游多家潮玩供应商（包装 / 半成品 / 贴纸）→ 自有研发与生产 → 多渠道销售（国内电商 + 内容推广 + 私域定制 + 海外平台）→ 下游客户 / 代理商 / 加盟商
- **总体目标**：一条可追踪的业务链（研发/BOM → 采购 → 生产 → 入库 → 销售 → 发货 → 财务记账）在系统中端到端跑通。

**实施策略**：不手调各服务 API，而是扩展各模块 `DbSeeder`，以统一业务键从单一契约 `DemoCompanyProfile.cs` / `DemoScenarioCatalog.cs` 幂等落地；服务重启自动补种，不改既有演示数据。

---

## 2. 需求来源（用户原话留痕）

| 来源编号 | 日期 | 用户原话（节选） | 派生需求 |
|---|---|---|---|
| SRC-01 | 2026-12-14 | "我是一个易尤集团，旗下有个 易潮玩 子公司 负责潮玩品类研发与销售。现有阿里巴巴潮玩店铺5家，百度百家号潮玩推广。抖音定制号，海外有亚马逊、速卖通、shopify等多个平台的店，形成产自销一条龙的大型综合公司。上游有多家潮玩供应商，品类囊括包装，半成品，贴纸。下游有很多客户，代理商，加盟商。" | YE-01～YE-05、YE-08～YE-14 |
| SRC-02 | 2026-12-15 | "下游有很多客户，代理商，加盟商。企微私域定制，主要有一定订单量，或者有小批量定制；1688客户 主要客户，批量发货，批量采集；百度加盟代理 网络大量潜客；抖音加盟 也有大量的潜客。" | YE-06、YE-07 |
| SRC-03 | 2026-12-16 | "业务员李四，有以下客户：①来源1688 郭志业 13008409432 淘乐乐淘宝店铺采购，定制500只鸣潮·凡人联名盲盒 型号MC-FRXX-LM-054-A 定金3万 27年1月21号出库；②来源抖音加盟 林美轩 13108409432 天使美贸易公司采购，询盘是否有批量儿童玩具定制；③来源企微私域 李百诚 13508409432 福州天成超市采购，每月按需订购童趣系列霹雳赛车(TQ-ETWJ-QC-044-1)/艾莎公主玩偶(TQ-ETWJ-WO-014-1)，每月23日前需主动询问缺货。" | YE-15～YE-17 |

> 说明：SRC-01 中"产供销一条龙"为**总体目标**，其中"产"与"供"的具体业务资料（产品、BOM、采购、生产流程细节）用户尚未给出，见第 4 节待补充资料清单。

---

## 3. 需求明细与状态

### 第一批：公司主数据（来源 SRC-01）— 已实现

| 编号 | 需求 | 验收标准 | 状态 | 实现位置 | 工作量 |
|---|---|---|---|---|---|
| YE-01 | 集团→子公司→部门组织架构落库 | UMC 部门树可见"易尤集团→易潮玩"子树（研发/电商/海外/供应链/渠道经销） | ✅ | UMC `DbSeeder.SeedCompanyProfileDepts`（ID 段 500+） | S |
| YE-02 | 电商渠道与店铺落库 | OMS 可见阿里 5 店、抖音定制号、海外亚马逊/速卖通/Shopify 店 | ✅ | OMS `OmsDbSeeder.SeedCompanyProfileShops` | S |
| YE-03 | 上游供应商及"供应品类" | MES 供应商列表 5 家，带包装/半成品/贴纸品类标签 | ✅ | MES `MesSupplier.Category` + 自愈 + 种子 + 前端列 | M |
| YE-04 | 下游客户及"客户类型" | CRM 客户列表 6 家，带客户/代理商/加盟商类型 | ✅ | CRM `CrmCustomer.CustomerType` + 前端列 | M |
| YE-05 | 百度百家号内容推广渠道 | OMS 有 `BAIDU` 渠道，`ChannelType=promotion`，不建订单店铺 | ✅ | OMS 渠道种子（走契约 `Channels`） | S |

### 第二批：下游获客与线索（来源 SRC-02）— 已实现

| 编号 | 需求 | 验收标准 | 状态 | 实现位置 | 工作量 |
|---|---|---|---|---|---|
| YE-06 | 企微私域定制渠道落库 | OMS 有 `WECHAT_PRIVATE` 渠道（`private_domain`），承载私域定制客户运营 | ✅ | OMS 渠道种子（走契约） | S |
| YE-07 | 潜在客户（线索）独立建模与转化 | CRM `/lead` 可见 7 条潜客线索，可按来源/阶段筛选、推进阶段、一键转为客户；转化幂等 | ✅ | CRM `CrmLead` 实体 + `crm_lead` 表 + `LeadService.ConvertAsync` + 前端页 | L |

### 第二批补充：李四名下三笔真实业务（来源 SRC-03）— 已实现

| 编号 | 需求 | 验收标准 | 状态 | 实现位置 | 工作量 |
|---|---|---|---|---|---|
| YE-15 | 三款潮玩产品 SKU 主数据 | PLM 有鸣潮联名盲盒/霹雳赛车/艾莎玩偶三款，型号= SkuCode，固定 ID 9001-9003 供跨库引用 | ✅ | PLM `PlmDbSeeder.SeedChiChaoWanProducts` | S |
| YE-16 | 李四三笔业务录入 | 郭志业定制合同(500只/定金3万/27-01-21出库)、林美轩询盘、李百诚月度订购(2 SKU)全部可见，归属李四 | ✅ | CRM `CrmDbSeeder.SeedLiSiBusiness` + 联系人/定金/询盘/合同链 | M |
| YE-17 | 每月23日缺货跟进提醒 | 两条周期提醒（李百诚两 SKU），负责人李四，CRM「跟进提醒」页可见、可标记本月完成 | ✅ | CRM `CrmFollowUpReminder` 实体 + `/api/follow-up-reminder` + 前端页 | M |

> **跨库关联说明**：CRM 与 PLM 是不同数据库，合同明细 `PlmProductId` 无法本地查询。方案为契约 `ProductIdFor(sku)` 定义固定 ID（9001-9003），PLM 播种时显式写入，CRM 直接引用——型号成为可追溯主数据，且无需跨库调用。

### 第三批：产供销一条龙业务流转（来源 SRC-01 总体目标）— 待补资料 / 待实现

| 编号 | 需求 | 验收标准 | 状态 | 主要涉及表 | 工作量 |
|---|---|---|---|---|---|
| YE-08 | 潮玩产品与 SKU 主数据 | PLM 有易潮玩产品/SKU（含名称、分类、渠道映射） | 🟡 表齐，缺数据 | `plm_product`、`plm_product_sku`、`plm_category` | M |
| YE-09 | 产品 BOM / 物料清单 | PLM→MES 有可用 BOM（成品→包装/半成品/贴纸） | 🟡 表齐，缺数据 | `plm_manufacturing_version`、`plm_manufacturing_bom_item`、`plm_material`、`mes_bom`、`mes_bom_item` | M |
| YE-10 | 采购流程（供应商→采购单→入库） | 采购单关联易潮玩供应商，审批后生成 WMS 入库单 | 🟡 有通用种子，缺易潮玩链路 | `mes_purchase_order`、`mes_purchase_item`、`wms_inbound_order`、`wms_inbound_item` | M |
| YE-11 | 生产流程（生产单→工序→完工入库） | 生产单可按 BOM 领料、报工，完工生成入库单 | ⬜ 缺数据且缺入库关联字段 | `mes_production_order`、`mes_routing`、`mes_operation_task`、`mes_work_order` | L |
| YE-12 | 多渠道销售订单 | 各渠道店铺产生订单，SKU 映射到易潮玩产品 | 🟡 跨境链路已有，缺国内/私域链路 | `oms_order`、`oms_order_item`、`oms_sku_mapping`、`oms_channel`、`oms_shop` | M |
| YE-13 | 财务记账闭环 | 销售应收、采购应付、凭证过账按业务键可追溯 | 🟡 跨境链路已有凭证，缺易潮玩全链 | `fin_ar_invoice`、`fin_ap_invoice`、`fin_voucher`、`fin_voucher_entry` | M |
| YE-14 | 端到端链路校验 | 一条易潮玩订单从研发→采购→生产→入库→销售→发货→记账全链可查 | ⬜ | 扩展 `DemoScenarioCatalog`（新增易潮玩链路） | L |

---

## 4. 待用户补充的业务资料

第三批需求目前**卡在资料**，而非系统能力。请按以下顺序补充（想到哪说到哪，不必一次齐全）：

1. **卖什么**：1～3 款潮玩产品/SKU 名称、大致售价；是否"原料→成品"组装关系（BOM）。
2. **BOM 结构**：成品由哪些包装/半成品/贴纸组成，各用量多少。
3. **采购**：向哪些已录供应商采购什么、数量、单价。
4. **生产**：是否自有生产、工序有哪些（如注塑→上色→组装→包装）、有无委外。
5. **关键数字**：订单数量、金额、日期，有几个说几个（缺省按合理值补）。
6. **特殊状态**：如某 SKU 库存告警、某笔应付未付、某单退货等。

---

## 5. 变更记录

| 日期 | 变更 | 提交 |
|---|---|---|
| 2026-12-14 | 第一批需求（公司主数据）落地，跨 UMC/MES/CRM/OMS | `16ffb85` |
| 2026-12-15 | 第二批需求（线索体系）落地，CRM + OMS | `18b7eb4` |
| 2026-12-15 | 本文档创建，需求来源与状态首次系统化追踪 | — |
| 2026-12-16 | SRC-03 李四三笔业务（YE-15～17）：PLM 三款产品 SKU + CRM 三客户/联系人/合同/定金/询盘/月度订购 + 周期提醒实体与页面 | 见 git log（feat: 李四三笔业务） |

---

## 6. 要改的表清单（工作量速览）

> **核对结论**：产供销链路的系统表结构**基本齐全**，关键跨系统关联字段（OMS `WmsOutboundOrderId`/`CrmContractId`/`ExternalOrderNo`、WMS 入库单 `MesPurchaseOrderId`/`MesWorkOrderId`、FIN 凭证 `Source`）原生都在。
> 因此第三批的绝大部分工作是**写 seeder 补数据**，而非改表结构。下表按"是否需要改列"分级。

### A. 已完成的表（前两轮，共 35 文件 / +1449 行）

| 表 | 模块 | 改动类型 | 需求 |
|---|---|---|---|
| `sys_dept` | UMC | 补数据（ID 段 500+） | YE-01 |
| `oms_channel` / `oms_shop` | OMS | 补数据（3+1 渠道、11 店） | YE-02/05/06 |
| `mes_supplier` | MES | **加 1 列** `Category` + 补数据 | YE-03 |
| `crm_customer` | CRM | **加 3 列** `CustomerType`/`SourceChannel`/`BusinessModel` + 补数据 | YE-04 |
| `crm_lead` | CRM | **新建表** + Service/Controller/前端页 | YE-07 |

### B. 第三批要动的表（产供销业务链）

| # | 表 | 模块 | 改动类型 | 依赖资料 | 工作量 |
|---|---|---|---|---|---|
| 1 | `plm_product` / `plm_product_sku` / `plm_category` | PLM | 补数据（潮玩产品/SKU） | 产品名称、售价 | S |
| 2 | `plm_manufacturing_version` / `plm_manufacturing_bom_item` / `plm_material` | PLM | 补数据（成品 BOM） | BOM 结构 | M |
| 3 | `mes_bom` / `mes_bom_item` | MES | 补数据（PLM 同步快照） | 同上（自动同步） | S |
| 4 | `mes_supplier` | MES | 已加 `Category`，补关联（供应商↔品类） | 无需新增 | — |
| 5 | `mes_purchase_order` / `mes_purchase_item` | MES | 补数据（PO→供应商→入库单） | 采购品/量/价 | M |
| 6 | `mes_production_order` / `mes_routing` / `mes_operation_task` / `mes_work_order` | MES | 补数据（生产单+工序） | 工序流程 | M |
| 7 | `wms_inbound_order` / `wms_inbound_item` | WMS | 补数据（采购/生产入库） | 随 5、6 派生 | S |
| 8 | `oms_sku_mapping` | OMS | 补数据（平台 SKU→PLM SKU） | 各平台 SKU | S |
| 9 | `oms_order` / `oms_order_item` | OMS | 补数据（各渠道销售单→出库单） | 订单量/金额/日期 | M |
| 10 | `wms_outbound_order` / `wms_outbound_item` | WMS | 补数据（销售出库） | 随 9 派生 | S |
| 11 | `fin_ar_invoice` / `fin_ap_invoice` / `fin_voucher` / `fin_voucher_entry` | FIN | 补数据（应收/应付/凭证，Source 挂业务键） | 结算方式 | M |
| 12 | `DemoScenarioCatalog.cs` | Common | 扩展契约（新增易潮玩完整链路 + 派生单号） | 上述资料齐全后 | M |

**第三批预估**：约 12 组表改动，**仅 0 处需加字段、0 处需建新表**，全部是幂等补数据 + 契约扩展；合计约 **M～L（数天～1～2 周）**，其中大部分工作量取决于用户提供业务资料的速度，而非编码。

### C. 明确不需要改的表

- `wms_inventory` / `wms_location` / `wms_warehouse`：通用仓架构刚重构完（v1.5.5 阶段 3.x），直接复用。
- `fin_account` / `fin_period` / `fin_profit_center` / `fin_organization`：财务主数据已就绪。
- 跨境 WMS 全套表（`wms_customs_*` / `wms_bonded_ledger` 等）：已有 `DemoScenarioCatalog` 三条链路，易潮玩国内/私域链路独立补，不碰跨境。

---

## 附：状态更新约定

每完成一条需求，更新本文件的"状态"列与"变更记录"表（含提交号），并在 `.workbuddy/memory/YYYY-MM-DD.md` 追加工作日志。数据与业务键的变更须同步到 [DEMO_COMPANY_PROFILE.md](DEMO_COMPANY_PROFILE.md) 与 `DemoCompanyProfile.cs`，保持单一真相源。
