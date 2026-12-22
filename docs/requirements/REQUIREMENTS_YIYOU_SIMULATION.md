# 易尤集团 · 易潮玩 — ERP 全流程模拟需求规格文档

> **文档性质**：基于用户口述资料整理的可追踪需求文档（需求来源逐条留痕，状态可持续更新）。
> **配套文档**：数据契约见 [DEMO_COMPANY_PROFILE.md](./DEMO_COMPANY_PROFILE.md)（单一真相源）；既有功能缺口见 [FEATURE_GAPS.md](./FEATURE_GAPS.md)。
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
| SRC-04 | 2026-12-16 | "先补产品 BOM 和采购流程的资料"；处理方式选择："根据合理的数据 Mock 生成，补齐缺失项"。 | YE-09、YE-10 |
| SRC-05 | 2026-12-16 | "为什么最常规的 OctopusOMS 订单管理查看不到这些数据"；处理选择："补 2 笔成交单"（郭志业定制 + 李百诚月度按 SKU 拆 2 张；林美轩询盘未成交，不生成订单）。 | YE-12 |
| SRC-06 | 2026-12-16 | "订单的筛选条件太少"；处理选择："全套筛选"（关键字 + 渠道 + 店铺 + 状态 + 订单类型 + 业务员 + 下单日期范围，条件叠加）。 | YE-18 |
| SRC-07 | 2026-12-16 | "FIN 财务管理 没有这块数据"；处理选择："销售+采购全套 + 按真实业务日期补期间"。诊断同 SRC-05：数据从未进 FIN 库。 | YE-13 |
| SRC-08 | 2026-12-16 | "FIN 还是太简单了，没有针对不同用户的 BI，譬如集团总裁的视角、业务员视角、会计人员的视角；帮我整理一副比较标准的 FIN 系统并列好各种开发细节"；处理选择：BI 维度底座用**分录扩展业务维度**；交付范围 = **规划文档 + 角色化 BI + 成本核算**。 | YE-19、YE-20 |
| SRC-09 | 2026-12-16 | "继续"（在提交 SRC-08 之后）；处理选择：**"按 Mock 补生产（YE-11）"**，并连带完成端到端链路校验（YE-14）。 | YE-11、YE-14 |
| SRC-10 | 2026-12-20 | "采购李梅，需要为一款'生肖系列盲盒'备货。MC 黄建伟 根据生产计划算出：需要采购 PVC 公仔半成品（白模）和 盲盒包装套件（外盒、内托、角色卡）。... 询价不是群发邮件等回复，而是：拆开问（公仔素体单价/喷漆移印加工费/模具费/包装套件单价）、带条件问（首单 5000 套 + 年度返单 3 万套，按量分档报价）、追着问（含不含模具摊销、含不含税、含不含运费）；模具归属是最大价格变量；交期跟催按工序（开模→泥样→注塑→上色→组装→包装）；异常处理（刮花/色差/烫金偏移→补货/返工/暂扣）；对账做三单匹配 + 台账（金额、交期达成率、异常次数）。日常重复工作：询价与比价、交期跟催与异常协调、对账与单据整理。'OctopusERP怎么对接这个询价的过程？'" | YE-34（业务颗粒度详解见 §3「第三批补充」） |
| SRC-11 | 2026-12-21 | "仓库主管蔡明，在标准生产仓储系统（WMS/EWM）中执行一天五大环节：①到货收货与上架——PDA 先扫库位码再扫物料码，差异拍照留证，扫错库位报警拦截，'货与位绑定'后才转在库可用；②生产领料与齐套发料——MES 计划→BOM 展开→齐套看板绿色→配套拣选波次'配餐'，交接区扫投料单+逐件确认'单料量'一致，漏扫不放行，所有权仓库→车间；③线边仓补料——min/max 双箱法/电子看板触发 JIT，扫线边位码+料码，主库扣减线边增加；④退料与余料闭环——逐件扫码接收，对比 BOM 理论损耗，偏少预警'超耗'需车间说明，偏多核查漏发错发，边角余料赋码入专属货位，下次同规格工单优先领用余料；⑤循环盘点与差异闭环——ABC 分类每天/每周/每月抽盘，差异必选原因并关联单据/操作人，生成调整单当日闭环，连续差异调取出入库与扫码日志定位。请用当前系统为蔡明执行整个物料生产仓的全过程，并创建生产仓看板以便于仓储人员对现有仓储的每一步都了如指掌。" | YE-35（业务颗粒度详解见 §3「第三批补充：生产仓」） |

> 说明：SRC-01 中"产供销一条龙"为**总体目标**。产品、BOM、采购由 SRC-03 + SRC-04 补齐；国内/私域销售订单由 SRC-05 补齐（OMS 订单管理现可见）；财务记账由 SRC-07 补齐（凭证管理/应收应付可见）；角色化 BI 与成本核算由 SRC-08 补齐（见 [FIN_SYSTEM_PLAN.md](../plans/FIN_SYSTEM_PLAN.md)）；生产流程（工单/报工/完工入库）与端到端链路校验由 SRC-09 补齐。**20 项需求已全部收口。**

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

### 第三批：产供销一条龙业务流转（来源 SRC-01 总体目标 / SRC-04 Mock）— 进行中

| 编号 | 需求 | 验收标准 | 状态 | 主要涉及表 | 工作量 |
|---|---|---|---|---|---|
| YE-08 | 潮玩产品与 SKU 主数据 | PLM 有易潮玩产品/SKU（含名称、分类、渠道映射） | ✅ | `plm_product`、`plm_product_sku`、`plm_category` | M |
| YE-09 | 产品 BOM / 物料清单 | PLM→MES 有可用 BOM（成品→包装/半成品/贴纸） | ✅ | `plm_material`、`plm_manufacturing_version`、`plm_manufacturing_bom_item`、`plm_manufacturing_operation`、`mes_product`、`mes_bom`、`mes_bom_item` | M |
| YE-10 | 采购流程（供应商→采购单→入库） | 采购单关联易潮玩供应商，审批后生成 WMS 入库单 | ✅ | `mes_purchase_order`、`mes_purchase_item`、`wms_inbound_order`、`wms_inbound_item` | M |
| YE-11 | 生产流程（生产单→工序→完工入库） | 生产单可按 BOM 领料、报工，完工生成入库单 | ✅ 按 Mock 补齐：3 张工单 + 12 道工序报工 + 3 张完工入库（数量与成交订单一致）；物料齐套由契约测试守护 | `mes_work_order`、`mes_work_order_process`、`wms_inbound_order`（`MesWorkOrderId` 回链） | L |
| YE-12 | 多渠道销售订单 | 各渠道店铺产生订单，SKU 映射到易潮玩产品 | ✅ 跨境 + 国内阿里店 / 企微私域订单均可见（SRC-05 补 3 张） | `oms_order`、`oms_order_item`、`oms_channel`、`oms_shop` | S |
| YE-13 | 财务记账闭环 | 销售应收（郭志业定金3万/应收3.4万、李百诚月度9,700）、采购应付（5张PO）、凭证过账按业务键可追溯，借贷平衡 | ✅ SRC-07 补齐易潮玩全链（凭证管理/应收应付可见） | `FinDbSeeder.SeedLiSiFinance` + `fin_ar_invoice`/`fin_ap_invoice`/`fin_voucher`/`fin_voucher_entry` + 补 `fin_period` 2026-12/2027-01 | M |
| YE-14 | 端到端链路校验 | 一条易潮玩订单从研发→采购→生产→入库→销售→发货→记账全链可查 | ✅ 契约级链路测试：跨模块固定 ID 唯一、业务时间线单调、订单↔生产↔出入库↔财务金额闭环 | `ChiChaoWanEndToEndChainTests`（WMS 测试项目）+ 各模块种子测试 | L |
| YE-18 | 订单管理多条件筛选 | `/orders` 支持关键字（订单号/平台单号/客户名/电话）、渠道、店铺、状态、订单类型、业务员（UMC ID）、下单日期范围，条件可叠加并正确分页 | ✅ | `OrderService.GetListAsync` + `OrderController.List` + `OrdersView.vue` + `api/index.ts` | S |
| YE-19 | 角色化 BI 看板 | 总裁（营收/毛利/净利/现金/应收应付 + 渠道·产品·客户·业务员排行）、业务员（仅本人业绩与回款，服务端强制过滤）、会计（待过账/期间/试算平衡/异常预警）三视角；首页按角色分流 | ✅ SRC-08 补齐（规划见 FIN_SYSTEM_PLAN.md） | `BiService` + `BiController` + `fin_user_role` + 三个看板组件 + `HomeView` 角色分发 | L |
| YE-20 | 成本核算 | 三款产品标准成本 = 直接材料(BOM 卷积) + 直接人工(工序工时) + 制造费用；成本可追溯到 BOM 物料与工序；出库自动结转 COGS | ✅ SRC-08 补齐（¥14.25 / ¥21.28 / ¥19.92） | `fin_cost_object` / `fin_product_cost` / `fin_cost_component` + `CostService` + `CostController` + `CostView.vue` | L |
| YE-21 | OMS 订单数据范围（行级权限） | 李四(yiyi_sales)登录 OMS 仅见本人订单(CreatedBy=3)；admin/租户管理员全量；前端 createdBy 传参不可绕过；详情/履约/写操作越权返回 404 | ✅ | `OmsPermissionService.ScopedUserId` + `OrderService.GetListAsync(scopeCreatedBy)` + `OrderController` 统一收紧 | M |
| YE-22 | PLM 成品/半成品统一产品模型 | 对齐主流：成品/半成品同为 plm_product，靠 ItemType 区分；3 种白胚提升为半成品产品(9101+，SkuCode=物料编码关联)；产品列表按类型筛选+标签；BOM 父项通用化(未来半成品可挂制造版本) | ✅ | `Product.ItemType` + `SeedSemiFinishedProducts` + 存量回填 + 前端筛选/标签 | M |
| YE-23 | FIN 凭证数据范围（行级权限） | 李四(yiyi_sales/本地 sales)登录 FIN 凭证页仅见本人 SalesRepId 的凭证；总裁/会计全量；前端无法绕过；越权详情/反查/过账/作废均 404 | ✅ | `FinPermissionService.GetScopedSalesRepIdAsync` + `VoucherService` 范围过滤 + `VoucherController` 统一收紧 | M |
| YE-24 | CRM 跟进提醒补齐（销售工作台第 1 步） | 李四登录即见本月到期/逾期缺货询问提醒（福州天成超市 23 日 + 其他客户另设日期）；可为客户新增/编辑/停用提醒；到期/逾期/本月完成服务端计算；业务员仅见本人 AssignedTo 提醒，admin 全量，assignedTo 传参不可越权，越权 CRUD 404 | ✅ | `FollowUpReminderService`(scope+到期计算+CRUD) + `FollowUpReminderController`(due/POST/PUT/DELETE) + 契约 `AdditionalReminders` + 前端弹窗/状态标签 | S~M |
| YE-25 | 正规 CRM 客户治理（归属/隐私/防私下联系） | 客户有负责人、归属部门、生命周期、隐私级别与保护期；业务员只看本人+公海+公司客户，他人 private 详情/写操作 404；查重只提示“已有主”不泄密；联系方式默认脱敏，明文需填理由并逐次留痕；跟进必须系统登记才计入有效跟进；公海可领取/退回，到期无跟进自动回池；管理员可查审计日志 | ✅ | 方案 `CRM_CUSTOMER_GOVERNANCE_PLAN.md` + `CustomerScopeService` + `CustomerService` 治理接口 + `CustomerController` 新端点 + 实体/存量自愈/seeder 回填 + 前端归属筛选/查重/领取/脱敏查看/跟进弹窗 | L |
| YE-26 | 李四客户梳理（按新治理模型落数据） | 3 家客户按类型与阶段落位：淘乐乐=成交/30天、天使美=加盟潜客/60天、福州天成=成交/30天，均李四专属+受限隐私；其余 CUS-EY/CUS-20260101/CUS-GARM 初始化为公海，线索 LED-EY 仍在 `crm_lead` 不进客户列表 | ✅ | 契约 `LiSiCustomerGovernance` + `CrmDbSeeder.SeedCustomerGovernance`（幂等，不覆盖领取/退回结果）+ `DEMO_COMPANY_PROFILE.md` 8.10 节 | S |
| YE-27 | CRM 工作台本月待办提醒 | 工作台 `/home` 新增「本月待办提醒」卡片：复用 `getFollowUpDue`（服务端强制范围），展示逾期/今日到期计数、客户名+SKU+每月触发日+动作+状态标签，有权限可就地「完成」，右上角「查看全部」跳跟进提醒页；李四登录即见本人 5 条周期性缺货询问提醒 | ✅ | `HomeView.vue` 加提醒区块（沿用跟进提醒页的状态口径与样式）+ `vue-tsc` 通过 + 浏览器实测 5 条正确渲染 | S |
| YE-28 | 订单履约状态：WMS 物料齐套 + MES 排产时间轴 | 订单详情新增「物料齐套与排产」卡片：按订单行 SKU 实时算齐套率（BOM 卷积含损耗 ÷ 可用库存，项数口径）+ 缺料清单，并展示 MES 工单计划开工/完工日与排产状态；无 BOM/无排产/系统不可达均降级不报错；业务员仅本人订单可见（复用订单范围过滤），admin 全量；不建 MRP 表、不自动下推采购/工单 | ✅ | WMS `KittingService`+物料库存播种/编码回填（方案 A）+ `InternalKittingController`；MES `ProductionScheduleQueryService` + `InternalProductionScheduleController`；OMS `FulfillmentEnrichmentService`+`/fulfillment-detail` 聚合端点（3s 超时降级）+ `OrdersView.vue` 卡片；全量 WMS 504/MES 176/OMS 121 + `vue-tsc` 全绿 | L |

| YE-29 | 履约链路可查性修复（模拟操作断点） | 整条履约链在 UI 上从头查到尾：库存页物料属性不再显示 `unknown`（优先质量维度标签）、新增「齐套检查」弹窗（成品 SKU + 数量 → 齐套率/缺料明细）；MES 工单页可按工单号/商品名/SKU 搜索、可查看 4 道工序报工明细；MES `/scheduling` 补齐资源/日历/生产订单/任务/已发布排产计划种子，看板无计划时自动定位到最近有排产的日期；WMS `/outbound` 支持按单号/收货方/备注搜索 | ✅ | WMS `KittingCheckController`（登录态 `/api/kitting/check`）+ `OutboundService` keyword 过滤 + `InventoryView.vue` 齐套弹窗/维度文案 + `OutboundView.vue` 搜索框；MES `WorkOrderService` keyword 过滤 + `WorkOrderListView.vue` 搜索与工序报工弹窗 + `MesDbSeeder.SeedChiChaoWanScheduling` + `SchedulingBoardView.vue` 自动定位日期；新增测试 WMS 3 / MES 3，全量 WMS 507 / MES 179 通过 + 前端 `vue-tsc` 通过 | M |
| YE-30 | 工单状态纠偏 + CRM 销售流程看板 | 纠正「今天 2026-12-18、计划 2026-12-28 开工的 WO-EY-001/002/003 却显示已完成」：三张工单改为 `scheduled`（已排产待开工），完工数 0、无实际起止与时效指标、工序为待开始计划工序，排产生产订单 `released`、任务 `pending`，存量库自动纠正旧 completed 数据；下游同步：未完工不生成完工入库单、销售出库单保持待发货、OMS 履约时间轴显示「已排产」。CRM 新增业务员「销售流程看板」`/sales-workbench`：一屏聚合订单→物料齐套→排产→生产→出库五步（实时跨 OMS/WMS/MES 内部接口），带刷新按钮与更新时间，缺料/未排产/上游不可用标为异常并可点击跳转 WMS 库存·出库、MES 工单·排产、OMS 订单对应页面；管理员看全量、业务员仅本人订单 | ✅ | 契约 `DemoCompanyProfile.ProductionOrders` 改 scheduled/0 完工/空实际日期；MES `MesDbSeeder` 种子与 `ReconcileChiChaoWanWorkOrderState` 存量自愈 + `WorkOrderService.StartAsync` 接受 scheduled；MES 前端工单状态/筛选/工序弹窗支持「已排产待开工」；WMS `InternalOutboundStatusController`、OMS `InternalOrderController`（内部密钥）、CRM `SalesWorkbenchService`+`SalesWorkbenchController`（/api/sales-workbench，3s 超时降级）+ `SalesWorkbenchView.vue`+路由/菜单（UMC `BusinessMenuSeeder` 增量补 `/sales-workbench`）；OMS/WMS/MES 页面支持 `?keyword=` 直达；新增 CRM `SalesWorkbenchTests` 7 项 + MES 自愈测试 1 项，更新 MES 4 项 / WMS 5 项断言；全量 WMS 507 / MES 180 / OMS 121 / CRM 102 / UMC 329 通过，CRM/MES/WMS/OMS vue-tsc 通过 | L |
| YE-31 | 货款动向：定金 / 已结单 / 四窗口成交量 | 回答「有多少定金、多少已结单，本月/本季度/半年/上年成交量多少」：FIN 新增货款动向聚合（定金=收款类型 deposit 合计 30,000 元 1 笔；已结单=应收发票全额收清 1 单 9,700 元；待收余额=郭志业 AR-LS-001 还差 4,000 元；四窗口成交量按应收发票日期、回款按收款日期：本月/本季度/半年各 43,700 元（2 单）、回款 39,700 元，上年 0），按业务员范围隔离（经应收凭证分录 SalesRepId），管理员全量；CRM 销售流程看板新增「货款动向」区块（3 汇总卡 + 4 窗口卡 + 定金/已结单/待收明细，独立 3s 超时降级不影响订单区）；收款类型落库（FIN `fin_ar_receipt.PaymentType`、CRM `crm_payment.PaymentType`：deposit 定金 / balance 尾款·进度款 / full 全款）并支持存量库加列与回填自愈 | ✅ | 契约 `DemoCompanyProfile.PaymentTypes` + `SalesWindows`（month/quarter/halfyear/lastyear 区间解析）；FIN `FinArReceipt.PaymentType` + `FinDbSeeder` 列自愈/`BackfillReceiptPaymentTypes` + `PaymentMovementService` + `GET /api/internal/payment-movement`（X-Internal-Secret，salesRepId=0 全量）+ `GET /api/bi/payment-movement`（当前用户）；CRM `CrmPayment.PaymentType` + `EnsurePortalSchema` 补列 + `BackfillPaymentTypes` + `SalesWorkbenchService` 聚合 `payments`（`ISalesWorkbenchUpstream.GetPaymentMovementAsync`）+ `SalesWorkbenchView.vue` 货款动向区块（定金/已结单/待收 + 四窗口 + 明细）；测试 FIN `PaymentMovementTests` 6 项、CRM `SalesWorkbenchTests` 新增 3 项与种子 1 项；FIN 112 / CRM 106 全绿，CRM vue-tsc 通过 | M |
| YE-32 | 集团账号跟进日志 | 销售每天跟进后，集团账号（admin / yiyi_admin）可在 CRM 统一查看跟进日志：跨客户列出手动登记与「跟进提醒标记完成」两类留痕，显示客户、负责人、记录人、渠道、内容、下一步与联系时间，支持负责人/客户/时间/关键字筛选；业务员不可查看全量日志 | ✅ | `CrmCustomerFollowUp` 增 `Source`/`CreatedByName`（存量列自愈）；`FollowUpReminderService.MarkDoneAsync` 首次完成写标准跟进日志 + 审计日志并更新有效跟进时间（同月重复点完成不重复留痕）；`CustomerService.GetFollowUpLogAsync` + `GET /api/customer/follow-up-log`（仅管理员，最多 500 条，日期左闭右开）；CRM `/follow-up-log` 页面与 UMC 菜单 81008；CRM 108 项测试通过、vue-tsc 通过 | M |
  98→| YE-33 | 报价管理 P0~P3：生命周期 / 版本 / 定价 / 审批 / 锁价 | 报价从结果列表升级为完整工作台：生命周期 草稿→激活→修订→关闭（审批作激活前门禁子状态）；修订生成新版本、原版 superseded 保留可查；从商机自动带出明细；价目表按客户维度匹配 + 取价快照（标准价/折扣/成本/毛利）；折扣权限矩阵内自动通过、超限路由 OA 审批；提交前 `precheck` 回答"能不能报/按什么价报/需要谁批"；转合同/订单默认锁价、改价需解锁留痕 | ✅ | `CrmQuote`/`CrmQuoteItem` 增生命周期与价格快照字段 + `EnsureQuoteSchema` 存量库自愈/状态迁移；新增 7 张表（版本日志/价目表/折扣策略/审批规则/审批日志/解锁日志）；`QuoteService` 生命周期 + `PricingService` 取价 + `ContractPricingService` 锁价；OA 报价审批模板 53；OMS 内部下单接口 `POST /api/internal/quote-order`；CRM `/quote/:id` 工作台 + `/pricing/rules` 规则页；CRM 117 / OMS 124 / OA 160 / UMC 329 全绿，vue-tsc 通过；详见 `QUOTE_MANAGEMENT_PLAN.md` | L |
| YE-34 | 盲盒采购询价（RFQ）P0~P3：拆项报价 / 阶梯价 / 模具台账 / 里程碑 / IQC / 绩效 | 采购员李梅可把「生肖系列盲盒」的 PVC 公仔白模 + 盲盒包装套件拆成供应商可报价的颗粒度发 RFQ：3 家供应商按分项（素体/喷漆移印/模具/包装）报价并带阶梯价（≤500 / 501-2000 / 2001-5000 / >5000）；比价看板横向对比 + 定标转采购单；模具台账记录归属/寿命/摊销方式；交期里程碑逐段跟催（开模→泥样→注塑→上色→组装→包装）；IQC 来料检验记录不良类型与处置；供应商绩效台账（交期达成率/质量合格率/异常次数/采购金额）。李梅、黄建伟加入 UMC，登录可看到各自的工作台（采购工作台 / MC 物控工作台） | ✅ | MES 新增 `mes_rfq`/`mes_rfq_item`/`mes_rfq_quote`/`mes_rfq_quote_line`/`mes_rfq_quote_tier`/`mes_tooling`/`mes_purchase_milestone`/`mes_iqc_inspection` 8 张表 + `RfqService`/`ToolingService`/`MilestoneService`/`IqcService`/`SupplierScorecardService`/`BuyerWorkbenchService`/`McWorkbenchService` + 控制器；UMC 新增 `limei`(511)/`huangjianwei`(512) 账号与 `yiyi_buyer`/`yiyi_mc` 角色 + MES 菜单；MES 前端新增 `/rfq`、`/rfq/:id`、`/buyer-workbench`、`/mc-workbench`、`/tooling`、`/iqc`、`/supplier-scorecard` 页面；方案与验收清单详见 `PROCUREMENT_RFQ_PLAN.md` | L |
| YE-35 | 生产仓五大环节全过程 + 生产仓看板（仓库主管蔡明） | ①收货上架：PDA 先扫库位码再扫物料码，扫错报警拦截，差异拍照留证，货位绑定后才转可用（退料回库 return→available）；②齐套发料：齐套看板红黄绿灯（BOM 含损耗卷积、项数口径），绿灯才可释放配套拣选波次，余料优先预占，交接区扫投料单逐件确认单料量一致、漏扫不放行，所有权仓库→车间（线边 in_production）；③线边补料：min/max 双箱法/电子看板低于 Min 自动触发 JIT 补到 Max，扫线边位码+料码校验，主库扣减线边增加；④退料余料：按完工数卷积 BOM 应退，逐件扫码接收，超耗必填车间原因否则禁闭环，余料赋码入专属货位独立台账、下次波次优先领用；⑤循环盘点：ABC 每天/每周/每月抽盘，差异必选原因（5 类）关联单据，生成调整单过账当日闭环，同物料连续差异自动预警。看板一屏聚合五步待办/齐套灯/线边水位/JIT/退料超耗/余料/盘点差异/连续差异预警/异常/最近流水。蔡明(caiming/513, yiyi_warehouse)登录即见生产仓菜单，写操作需 wms:production:manage，读全员开放 | ✅ | WMS 新增 12 实体（上架任务/拣选波次+行/线边规则/JIT 补料/退料单+行/余料台账/循环盘点+行/库存调整+行）+ 7 服务（Putaway/ProductionPicking/LineSide/MaterialReturn/Remnant/CycleCount/ProductionBoard）+ 7 控制器 + `wms:production:manage` 权限；契约 `DemoCompanyProfile.ProductionWarehouse`（WH-003 八库位 + WH-EY-LS 线边仓 + CM- 段单据快照）+ `WmsDbSeeder.SeedCaiMingProductionWarehouse` 幂等；UMC `caiming`(513)/`yiyi_warehouse`(RoleId=14) + 生产仓菜单组 20111/菜单 21101-21106/按钮 22101；WMS 前端 `/production-board` + 五个作业页（PDA 扫码模拟对话框）；新增测试 35 项（服务 25 + 端点 10 含蔡明全天五环节 E2E），种子与作业全程守护三款工单齐套 rate=1 | L |

| YE-36 | 易尤案例人员与业务落入 OA（组织 / 花名册 / 审批 / 公告 / 考勤 / 会议） | 需求文档里的易尤案例人员在 OA 系统可见可用：集团(500)/易潮玩(501)/研发(502)/电商(503-505)/供应链(506)/渠道(507) 组织树；`yiyi_admin`(510)/`limei`(511)/`huangjianwei`(512)/`caiming`(513) 同步用户 + 李四(3) 岗位归属；在职花名册；YE-34 采购定标/模具摊销报销、YE-35 生产仓盘点补卡审批；易潮玩生产仓作业规范/盲盒定标/超耗与连续差异闭环公告；固定日期案例考勤与会议预订。与章鱼科技旧数据隔离：易尤管理员/员工使用专属 OA 角色 `yiyi_oa_admin`/`yiyi_oa_user`（全量/日常权限），不复用 `oa_admin`/`oa_user`，避免污染既有审批角色策略（会签票数）与流程定义数 | ✅ | `OaDbSeeder.SeedYiYouOaCases` 幂等（业务键：DeptId / UserName / (UmcUserId,DeptId) / UmcUserId / Title / BusinessKey / (UmcUserId,Date) / 会议室 Name / 会议 Title）；开发库误占 511-513 的测试残留自动让位为负 UmcUserId；`OaPermissions.RolePermissions` 增两个专属角色；新增 3 项测试（存在性/幂等/残留让位），OA 全量 166 绿 | M |

### 第三批补充：盲盒采购与物控业务场景详解（来源 SRC-10 / YE-34）— 已实现

> 本节把采购员**李梅**（UMC `limei`/511，角色 `yiyi_buyer`）与物控 **MC 黄建伟**（UMC `huangjianwei`/512，角色 `yiyi_mc`）围绕「**生肖系列盲盒**」备货的四段重复工作逐条留痕，并映射到已落地能力。功能实现与数据模型见 [PROCUREMENT_RFQ_PLAN.md](../plans/PROCUREMENT_RFQ_PLAN.md)；人物 / 供应商 / 物料主数据见 [DEMO_COMPANY_PROFILE.md](./DEMO_COMPANY_PROFILE.md)。
> **场景前提**：设计部已确认 3D 图，**模具尚未开**；黄建伟按生产计划（MRP）算出需采购 **PVC 公仔半成品（白模）** 与 **盲盒包装套件（外盒 / 内托 / 角色卡）**，交由李梅询价备货。

#### 询价前准备：先拆 BOM，再分品类（报价颗粒度）

盲盒半成品不能笼统问"多少钱一个"，必须拆成供应商能报价的颗粒度：

| 品类 | 必须问清的报价维度 | 系统落点 |
|---|---|---|
| 公仔半成品 | 材质（PVC/ABS）、尺寸、是否含**隐藏款独立模具**、上色要求（素体 / 喷漆 / 移印）、组装复杂度（有无磁吸配件） | RFQ 询价行 `SpecJson` 规格快照（PLM 属性冻结，设计变更不回溯已报价）；模具台账 `ToolingType=hidden_variant` |
| 包装套件 | 外盒克重与工艺（烫金 / UV / 哑膜）、内托材质（吸塑 / 植绒）、角色卡纸张与印刷、防伪贴 | 同上；演示物料 `MAT-EY-010`（外盒 350g 白卡覆哑膜局部烫金 + 吸塑内托 + 角色卡 + 镭射防伪贴） |
| **模具归属（最大价格变量）** | 模具费谁出？计入单价摊销 vs 单独报价？后续订单量能否摊薄模具成本？ | 模具台账 `Ownership`(company/supplier/shared) + `AmortizeMode`(unit_price/separate/one_time) + `LifeShots`/`AmortizedQty` |

**招标参考（报价梯度依据）**：南航文创盲盒招标仅"财神速递"一款即明确要求——主体 PVC/ABS、强磁磁吸、滑轮可动、单盒 350g 白卡覆哑膜局部烫金、端盒 400g 白卡、镭射防伪贴、7 层瓦楞装箱。这些细节直接决定供应商报价梯度，已固化进询价行规格快照与演示物料。

#### 日常重复工作一：询价与比价（不是发一次就完）

李梅找 **3 家有盲盒生产经验的工厂**（`SUP-EY-006` 东莞潮玩一厂 / `SUP-EY-007` 汕头澄海玩具二厂 / `SUP-EY-008` 揭阳榕城盲盒三厂），询价三问：

| 问法 | 业务要求 | 系统落点 |
|---|---|---|
| **拆开问** | 分别报"公仔素体单价 / 喷漆移印加工费 / 模具费 / 包装套件单价"，否则总价混在一起无法判断哪家贵在哪 | 分项报价行 `CostType`(material/process/tooling/packaging) + 比价看板按供应商 × 成本类型矩阵 |
| **带条件问** | 明确首单量（5000 套）+ 年度返单预期（3 万套）；按量分档 ≤500 / 501-2000 / 2001-5000 / >5000，单价差异显著 | RFQ 头 `EstFirstBatchQty`/`EstAnnualQty` + 阶梯价表 `mes_rfq_quote_tier`，按首单量自动取档 |
| **追着问** | 追问含不含模具摊销 / 含不含税 / 含不含运费 / 隐藏款模具是否另算 / 包装是简易白盒还是彩盒 | 报价头 `TaxIncluded`/`FreightIncluded` + 每行 `Note` 标"模具摊销含否" |

**阶梯价示例（云南空港 PVC 盲盒预算口径）**：500 件以下 **23.75 元/件** → 5000 件以上降至 **17.75 元/件**；演示数据每项均带 4 档阶梯，切换数量档位单价随之变化。

#### 日常重复工作二：交期跟催与异常协调

盲盒半成品涉及多道工序（注塑 → 上色 → 组装 → 包装），任一环卡住都影响上市：

| 阶段 | 跟催要点 | 系统落点 |
|---|---|---|
| 模具阶段 | 开模通常 15-20 天，泥样确认后做大货又 15-20 天；每周甚至每天问进度（泥样何时出？确认后工厂排产了吗？） | 里程碑 `开模 → 泥样确认`，`PlannedDate` vs `ActualDate`，逾期自动 `delayed` 并在工作台提醒 |
| 注塑与上色 | PVC 注塑后需喷漆 / 移印；隐藏款颜色特殊可能人工手涂，产能瓶颈往往在此；盯"上色车间排到哪天了" | 里程碑 `注塑 → 上色`；MC 物控工作台排产 / 在途视图 |
| 包装配套 | 公仔好了盒子没到一样出不了货；外盒印刷厂与公仔厂通常两家，分别催、协调两边到货时间对齐 | 里程碑 `组装 → 包装 → 发货`；多 PO 里程碑并列跟催 |
| **异常处理** | 来料抽检发现刮花 / 色差 / 烫金位置偏移 → 拍照 → 发供应商 → 要求补货或返工 → 确认补货交期 → 通知仓库暂扣 | IQC `DefectType`(scratch/color/hot_stamp_offset) + `Disposition`(rework/return/replace/concession) + `ReplacementDueDate`/`PhotoUrl`；仓库暂扣走 WMS 质检分级 |

#### 日常重复工作三：对账与单据整理

| 动作 | 业务要求 | 系统落点 |
|---|---|---|
| 核对送货单与采购订单 | 数量、单价、规格是否一致 | WMS 入库 `MesPurchaseItemId`/`PurchaseUnitPrice` + RFQ 规格快照带入 PO `Spec` |
| 处理发票（三单匹配） | 供应商开票后与入库单、订单做三单匹配 | 复用 FIN `FinSupplierInvoice` + `PurchaseMatchingService`；采购工作台经内部接口 `/api/internal/matching-summary` 汇总（3s 超时降级不阻断） |
| 更新台账 | 记录本次采购金额、交期达成率、异常次数；月底汇总给主管，也是下次比价压价的依据 | 供应商绩效 `SupplierScorecardService`：`TotalAmount` / `OnTimeRate` / `QualityRate` / `ExceptionCount` |

#### 简化询价对比示例与价值判断（首单 5000 套，含模具摊销）

| 项目 | A 厂 | B 厂 | C 厂 |
|---|---|---|---|
| 公仔素体（含喷漆） | 8.5 元 | 7.8 元 | 9.2 元 |
| 模具费（摊销后） | 1.2 元 | 2.0 元 | 0.8 元 |
| 包装套件 | 4.5 元 | 4.2 元 | 5.0 元 |
| **合计** | **14.2 元** | **14.0 元** | **15.0 元** |

**采购员在重复询价之外真正产生价值的判断**（不止看总价）：

- 表面 B 厂最便宜（14.0），但需追问 **B 厂模具费高，是模具寿命短（可能只够 3 万次）还是精度高**；
- C 厂总价高（15.0）但**模具摊销低（0.8）**，若**返单量大，长期单价可能反超** B 厂。
- 系统落点：比价看板 `/api/rfq/{id}/compare` 输出**长期成本测算**（按年度返单量摊薄模具），支撑"短期最便宜 ≠ 长期最优"的定标决策；演示种子 `RFQ-20261220-001` 三家报价即按此表落地（A=14.2 / B=14.0 / C=15.0）。

#### 角色与工作台映射

| 角色 | UMC 账号 | 默认工作台 | 核心待办 |
|---|---|---|---|
| 采购李梅 | `limei`(511) / `yiyi_buyer` | `/buyer-workbench` | 草稿 / 待报价 / 待比价定标 / 待转 PO 的 RFQ、报价到期、逾期里程碑、IQC 异常、三单匹配概览、供应商绩效 Top、模具状态 |
| 物控黄建伟 | `huangjianwei`(512) / `yiyi_mc` | `/mc-workbench` | MRP 采购缺口、采购申请待办、在途采购单、缺料 / 临期预警、模具 / 里程碑风险 |

> **状态**：以上四段重复工作 + 比价价值判断 + 双工作台均已由 YE-34 落地（MES 8 表 + 7 服务 / 控制器 + 7 前端页 + UMC 账号 / 角色 / 菜单），验收清单见 [PROCUREMENT_RFQ_PLAN.md](../plans/PROCUREMENT_RFQ_PLAN.md) 第 8 节。本节为**业务原话颗粒度留痕**，与 YE-34 功能摘要互补，不新增需求项。

### 第三批补充：生产仓五大环节业务场景详解（来源 SRC-11 / YE-35）— 已实现

> 本节把仓库主管**蔡明**（UMC `caiming`/513，角色 `yiyi_warehouse`）在标准生产仓储系统（WMS/EWM）中**一天的五大环节**逐条留痕，并映射到已落地能力。数据契约见 [DEMO_COMPANY_PROFILE.md](./DEMO_COMPANY_PROFILE.md) 8.11 节；功能实现为 WMS 12 实体 + 7 服务/控制器 + 前端看板与五个作业页。
> **场景前提**：主仓 `WH-003`（原材料仓）+ 线边仓 `WH-EY-LS`（产线工位旁）；三款工单 `WO-EY-001/002/003` 物料齐套率均为 1（绿灯），蔡明的一天围绕 **WO-EY-002（童趣系列·霹雳赛车，计划 100 辆、已完工 90 辆）** 展开。

#### 环节①：到货收货与上架（货与位绑定）

| 动作 | 业务要求 | 系统落点 |
|---|---|---|
| 到货收货 | ASN 预约到货，实收与预期比对；短装等差异**拍照留证**并通知采购索赔，确认前不写可用库存 | `ASN-CM-001`（MAT-EY-001 应收 200 实收 180 短装 20 / MAT-EY-002 全收 150）+ `wms_receiving_diff`（DiffType=short，Reason 留证）+ 收货单 `IN-CM-001/002`（inspect 待检） |
| 来料质检 | 收货入待检区，IQC 合格后放行 | `IQC-CM-001/002`（pending）+ QC-01 待检库存（inspect，**不计齐套**） |
| PDA 上架 | **先扫库位码再扫物料码**；扫错库位/物料**报警拦截**；货与位绑定后才转在库可用 | `PutawayService.ScanConfirmAsync` 双码校验 + `wms_putaway_task`（推荐库位 vs 实际库位）；退料回库上架把 return 态转 available |
| 演示快照 | 退料回库上架任务待执行 | `PT-CM-001`（MAT-EY-006 10.1 从 RTN-01 → A-01-03，return→available） |

#### 环节②：生产领料与齐套发料（配餐式波次 + 所有权转移）

| 动作 | 业务要求 | 系统落点 |
|---|---|---|
| 齐套看板 | MES 计划→BOM 展开（含损耗卷积）→齐套率红黄绿灯；**绿灯才可发料** | `KittingService.ComputeAsync`（全仓 available 且非 bonded，项数口径）+ `ProductionPickingService.KittingBoardAsync`（complete→green / ≥0.5→yellow / 否则 red） |
| 配套拣选波次 | 按工单 BOM 一次性配齐所有物料（"配餐"），**余料优先预占**，主库锁定缺口 | `ReleaseWaveAsync`：齐套不足禁释放、同工单禁重复活跃波次；余料台账扣 ReservedQty、主库 LockedQty=Required−Remnant |
| 逐件扫码拣选 | 超需求/波次外物料拦截 | `ScanPickAsync`（pickedQty 累加，超扫/外料报错） |
| 交接放行 | 交接区**扫投料单**+逐件确认"单料量"一致，**漏扫不放行**（列缺料清单） | `HandoverAsync`：feedDocNo 必填、漏扫拦截；主库扣 LockedQty、余料台账扣 RemnantQty、线边 LS-IN 以 in_production 增全量——**所有权仓库→车间** |
| 演示快照 | WO-EY-002 波次已交接 | `WV-CM-001`（handed_over，投料单 `TL-CM-001`）+ LS-IN 在制 MAT-EY-004=5.3（超耗未退部分） |

#### 环节③：线边仓补料（min/max 双箱法 / 电子看板 JIT）

| 动作 | 业务要求 | 系统落点 |
|---|---|---|
| 触发规则 | 工位线边存量低于 Min 且无在途 → 自动生成 JIT 补到 Max；双箱法/电子看板两种触发方式 | `wms_line_side_rule`（LS-01 MAT-EY-001 50/200 two_bin、LS-02 MAT-EY-002 40/160 kanban、LS-03 MAT-EY-003 100/400 two_bin）+ `CheckTriggersAsync` |
| 配送确认 | **扫线边位码+料码**校验，主库扣减、线边增加（in_production） | `DeliverAsync` 双码拦截 + `StockLedgerService` 双向流水（refType=JIT_REPLEN） |
| 演示快照 | LS-01 存量 30 低于触发线 50 | `JIT-CM-001`（pending，补 170 至 200） |

#### 环节④：退料与余料闭环（超耗预警 + 余料优先领用）

| 动作 | 业务要求 | 系统落点 |
|---|---|---|
| 退料核算 | 按**完工数**卷积 BOM 理论消耗，应退=实发−理论消耗 | `MaterialReturnService.CreateAsync`（WO-EY-002 完工 90，计划 100） |
| 逐件扫码接收 | 车间盘点退料逐件扫码入待退料区 | `ScanReceiveAsync` + RTN-01 return 态库存（MAT-EY-004=5 / MAT-EY-005=8.2 / MAT-EY-006=10.1） |
| 超耗门禁 | 实退<应退 → 预警"超耗"，**车间必须说明原因**否则禁闭环；实退>应退 → 提示核查漏发/错发 | `CloseAsync`：overConsumption 且原因为空报错；偏多返回 warnings |
| 余料赋码 | 边角余料赋码入**专属货位**（独立台账，不占可用库存），下次同规格工单**优先领用** | `wms_remnant`（`RM-EY-000001` MAT-EY-005 吸塑裁切余料 2 套 → B-01-01）；波次释放时余料优先预占 |
| 退料回库 | 合格退料经上架转可用 | `CloseAsync` 生成 return 上架任务 + `PutawayService` return→available |
| 演示快照 | MAT-EY-004 只退 5（应退 10.3，超耗 −5.3 待车间说明） | `RT-CM-001`（receiving） |

#### 环节⑤：循环盘点与差异闭环（ABC 抽盘 + 连续差异定位）

| 动作 | 业务要求 | 系统落点 |
|---|---|---|
| ABC 抽盘 | A 类每天 / B 类每周 / C 类每月，按库位 ABC 属性抽库存行生成账面快照 | `CycleCountService.GenerateAsync` + `CycleFrequencyDays`（A=1/B=7/C=30）；A 位 MAT-EY-001/004/007、B 位 002/005/008、C 位 003/006 |
| 差异必选原因 | 差异必选原因（出库未记账/发料错误/退料未入账/收货差错/其他）并**关联单据/操作人** | `ConfirmDiffAsync`（ValidDiffReasons 5 类门禁）→ 生成 pending 调整单 |
| 当日闭环 | 调整单过账扣补库存，来源盘点同步闭环 | `ApplyAdjustAsync`（StockLedger refType=STOCK_ADJUST，盘点 closed） |
| 连续差异预警 | 同物料近 N 天≥2 次差异 → 调取出入库与扫码日志定位 | `RepeatDiffAlertsAsync` + 看板 repeatDiffAlerts 区块 |
| 演示快照 | 昨日已闭环 + 今日差异待确认（同物料连续差异） | `CC-CM-000`（closed，MAT-EY-004 −1 漏出库关联 OUT-LS-001）+ `ADJ-CM-000`（applied）+ `CC-CM-001`（diff_pending，MAT-EY-004 −2 待确认） |

#### 生产仓看板（一屏了如指掌）

`GET /api/production-board` 聚合：**五步待办/今日完成**、齐套红黄绿灯与缺料明细、上架待办、活跃波次、线边水位（低于 Min 高亮）、JIT 待配送、退料超耗项、余料在库、盘点差异/待过账调整、**连续差异预警**、异常条带（扫错/超耗/缺料/差异）、最近库存流水。前端 `/production-board` 看板 + 五个作业页（`/putaway`、`/production-picking`、`/line-side`、`/material-return`、`/cycle-count`），PDA 扫码以对话框模拟，拦截信息红色高亮。

#### 角色与权限映射

| 角色 | UMC 账号 | 默认入口 | 权限 |
|---|---|---|---|
| 仓库主管蔡明 | `caiming`(513) / `yiyi_warehouse`(RoleId=14) | WMS `/production-board` | 生产仓菜单组（看板+五作业页）+ `wms:production:manage` 写权限；读端点全员开放 |

#### 案例实录：蔡明的一天（从到货到日终盘点）

> 以下按**真实作业时间线**串起五大环节，数值均取自种子快照（CM- 段单据），可在系统里逐步复盘。这一天的价值不在"扫码动作本身"，而在**每个拦截点把问题挡在源头**：扫错库位、漏扫投料、超耗无说明、连续盘点差异——每一处都是仓库主管真正产生判断的地方。

**08:30 · 上班第一眼看板**：登录后直达 `/production-board`，一屏看到五步待办——上架 1 项待处理（退料回库）、齐套三款工单全绿、活跃波次 1 个（已交接）、线边 LS-01 低于触发线已生成 JIT、退料 RT-CM-001 有 1 项超耗待说明、今日 A 类盘点 CC-CM-001 有差异待确认，且 MAT-EY-004 **连续两天盘点差异**（昨日 −1、今日 −2）被高亮预警。**异常不是等出来的，是看板主动推到面前的。**

**09:00 · 环节①收货上架**：核对 `ASN-CM-001`，MAT-EY-001 应收 200 实收 **180（短装 20）**——拍照留证、通知采购索赔，短装差异确认前不写可用库存；MAT-EY-002 全收 150 入 QC-01 待检。PDA 上架时先扫库位码 `A-01-01` 再扫物料码——**故意先扫 `A-01-02` 试错被拦截报警**（推荐库位与实际不符），改扫正确库位后货位绑定，库存才从 inspect 转 available。待办里还有一张 `PT-CM-001`：MAT-EY-006 退料回库 10.1 从 RTN-01 上到 A-01-03，同样双码确认后 return→available。

**10:30 · 环节②齐套发料**：`WO-EY-002`（霹雳赛车 100 辆）齐套灯**绿色**——BOM 含损耗卷积后各项物料全仓 available 充足。释放配套拣选波次 `WV-CM-001` 时，系统发现 `RM-EY-000001` 有余料 2 套（MAT-EY-005 吸塑裁切余料），**优先预占余料**，主库只锁定缺口部分；同工单已有活跃波次则拒绝重复释放。拣选时逐件扫码，超需求或波次外物料直接拦截。交接区扫投料单 `TL-CM-001` 并逐件确认"单料量"一致——**故意漏扫一项，系统不放行并列出缺料清单**；补齐后放行，主库扣锁定量、余料台账扣预占量，线边 LS-IN 以 in_production 增全量，**所有权从仓库转移到车间**。

**13:00 · 环节③线边补料**：LS-01 注塑工位 MAT-EY-001 线边存量只剩 **30，低于 Min=50**，且无在途——电子看板自动触发 `JIT-CM-001`，按双箱法补至 Max=200（补 170）。配送时 PDA 扫线边位码 `LS-01` + 料码 `MAT-EY-001` 双码校验（**扫错工位被拦**），主库扣减、线边增加，全程留 `JIT_REPLEN` 流水。

**14:30 · 环节④退料闭环**：车间完工 90 辆（计划 100）退料，`RT-CM-001` 按 BOM 卷积理论消耗算出应退。逐件扫码接收：MAT-EY-004 只退 **5，应退 10.3，超耗 −5.3**——系统标红预警，**车间不填原因就不让闭环**；MAT-EY-005 退 10.2 其中 2 套边角余料赋码 `RM-EY-000001` 入 B-01-01 专属货位（独立台账不占可用库存，下次同规格工单优先领用）；MAT-EY-006 退 10.1 生成回库上架任务。闭环时超耗原因补齐、偏多项提示核查漏发错发，合格退料经上架转可用。**余料不是废料，是被重新纳入可用资源的闭环节点。**

**16:00 · 环节⑤循环盘点**：生成今日 A 类盘点任务 `CC-CM-001`，抽 A-01-01 库位 MAT-EY-001/004/007 三个快动品。录入实盘后 MAT-EY-004 账面 vs 实盘差 **−2**，差异必须选原因（出库未记账/发料错误/退料未入账/收货差错/其他）并关联单据号，确认后生成调整单当日过账闭环。**看板同时亮起连续差异预警**：MAT-EY-004 昨日 `CC-CM-000` 已 −1（漏出库关联 OUT-LS-001）、今日 −2——连续两天同物料差异，触发调取出入库与扫码日志定位，而不是当成一次偶发小事放过。

**日终复盘**：全天所有库存增减——上架、发料、JIT 补料、退料、盘点调整——都在 `wms_bonded_ledger` 留流水（refType 分别为 PUTAWAY / PROD_ISSUE / JIT_REPLEN / MAT_RETURN / STOCK_ADJUST），任何一笔都能反查到操作人与关联单据。看板"最近流水"一屏可追溯。

#### OA 联动：易尤案例人员在办公系统的落点（YE-36）

> 需求文档中的案例人物不止在业务模块出现，OA 也同步落地，让「全流程模拟」在办公侧闭环。重启 OA 服务后由 `OaDbSeeder.SeedYiYouOaCases` 幂等补种，与既有章鱼科技/海星科技数据隔离。

| 人物 | OA 同步用户（UmcUserId） | 岗位 | 关联案例 |
|---|---|---|---|
| 易尤管理员 | `yiyi_admin`(510) | 易尤集团·集团管理员 | 全量 OA 权限（专属角色 `yiyi_oa_admin`），审批链终点 |
| 采购李梅 | `limei`(511) | 供应链部·采购员 | 生肖盲盒三家比价定标审批（RFQ-20261220-001）+ 定标评审会 |
| 物控黄建伟 | `huangjianwei`(512) | 供应链部·物控 MC | 模具摊销报销 + 定标/复盘会参会 + 盘点差异看公告 |
| 仓库蔡明 | `caiming`(513) | 供应链部·仓库主管 | 生产仓日终盘点补卡审批（CC-CM-001）+ 早班考勤 + 复盘会 |
| 业务员李四 | `lisi`(3) | 渠道经销部·业务员（追加，既有技术部主岗不动） | 沿用既有 oa_user 角色，不参与易尤专属角色 |

OA 案例数据：在职花名册 5 人、三条公告（生产仓作业规范 / 盲盒定标通报 / 超耗与连续差异闭环要求）、三条图流程待办（采购定标 / 模具摊销 / 盘点补卡）、固定日期案例考勤、两间易尤会议室与两场案例会议。**隔离设计**：易尤人员使用 `yiyi_oa_admin`/`yiyi_oa_user` 专属角色，既有 `oa_admin`/`oa_user` 的角色策略不变（会签票数与审批链保持原语义），`wf_definition` 仍为 4 个。

> **状态**：五大环节 + 看板均已由 YE-35 落地（WMS 12 实体 + 7 服务/控制器 + 7 前端页 + UMC 账号/角色/菜单 + 35 项测试含蔡明全天 E2E）；OA 联动由 YE-36 落地。**关键不变量**：种子与作业全程守护三款工单齐套 rate=1（主仓 available 不减，线边/待检/退料分别走 in_production/inspect/return 态）。本节为**业务原话颗粒度留痕**，与 YE-35 功能摘要互补，不新增需求项。

### 当前进度总览（截至 2026-12-21）

| 指标 | 数值 |
|---|---|
| 需求总数 | 36 项 |
| ✅ 已实现 | **36 项（全部收口）** |
| ⬜ 待补 | 0 项 |
| 已覆盖模块 | UMC / PLM / MES / WMS / CRM / OMS / FIN / OA |
| 本轮全量回归 | WMS 560 ｜ UMC 335 ｜ OA 166 全绿（含 YE-35 新增 35 项、YE-36 新增 3 项）；其余模块沿用 YE-34 口径 |
| 销售工作台 | 方案见 [SALES_WORKBENCH_PLAN.md](../plans/SALES_WORKBENCH_PLAN.md)；提醒 / 齐套与排产 / 流程看板 / 货款动向均已落地（YE-24/27/28/29/30/31） |
| 采购询价 RFQ | 方案见 [PROCUREMENT_RFQ_PLAN.md](../plans/PROCUREMENT_RFQ_PLAN.md)；拆项报价 / 阶梯价 / 模具台账 / 里程碑 / IQC / 绩效 / 两个工作台均已落地（YE-34）；业务颗粒度详解见 §3「第三批补充」 |
| 生产仓五大环节 | 蔡明收货上架 / 齐套发料 / 线边补料 / 退料余料 / 循环盘点 + 生产仓看板均已落地（YE-35）；业务颗粒度详解见 §3「第三批补充：生产仓」 |
| OA 办公联动 | 易尤组织树 / 510-513 与李四账号岗位 / 花名册 / YE-34/35 审批 / 公告 / 考勤 / 会议已落地（YE-36），与章鱼科技旧数据隔离；见 §3「第三批补充：生产仓」OA 联动小节 |
| 数据落地点 | 各模块 `DbSeeder`（服务启动时幂等补种） |

---

## 4. 待用户补充的业务资料

**20 项需求已全部按合理 Mock 收口**（YE-11 生产、YE-14 端到端校验于 2026-12-16 补齐），目前**无阻塞项**。以下资料若后续提供，可直接替换对应 Mock 值（均在 `DemoCompanyProfile.cs` 单一契约内，改一处全模块生效）：

1. ~~卖什么：1～3 款潮玩产品/SKU 名称、大致售价~~ ✅ 已由 SRC-03 落地（YE-15）。
2. ~~BOM 结构：成品由哪些包装/半成品/贴纸组成，各用量多少~~ ✅ 已由 SRC-04 合理 Mock（YE-09，见 DEMO_COMPANY_PROFILE 第 8 节）。
3. ~~采购：向哪些已录供应商采购什么、数量、单价~~ ✅ 已由 SRC-04 合理 Mock（YE-10，6 张 PO 共 ¥20,140，含贴纸追加备料 PO-EY-006）。
4. ~~生产：是否自有生产、工序有哪些、有无委外~~ ✅ 已按 Mock 补齐（YE-11：自有生产、4 道工序、无委外；3 张工单 + 12 道报工 + 3 张完工入库）。**可替换项**：车间名称、工序工时、报工不良率、操作工姓名、计划/实际日期。
5. ~~关键数字：订单数量、金额、日期~~ ✅ 三笔业务数字已落地；月度订单数量（100 只/SKU）为合理 Mock，可随时改。
6. ~~结算方式/财务记账~~ ✅ 已由 SRC-07 合理 Mock（YE-13：定金/应收/应付/付款凭证；6 张 PO 中 4 全付 + 2 部分付演示 closed/partial）。
7. ~~端到端链路校验（YE-14）~~ ✅ 已由契约级链路测试守护（跨库 ID 唯一 / 时间线单调 / 数量金额闭环），数据变更若破坏链路会直接测试失败。

---

## 5. 变更记录

| 日期 | 变更 | 提交 |
|---|---|---|
| 2026-12-14 | 第一批需求（公司主数据）落地，跨 UMC/MES/CRM/OMS | `16ffb85` |
| 2026-12-15 | 第二批需求（线索体系）落地，CRM + OMS | `18b7eb4` |
| 2026-12-15 | 本文档创建，需求来源与状态首次系统化追踪 | — |
| 2026-12-16 | SRC-03 李四三笔业务（YE-15～17）：PLM 三款产品 SKU + CRM 三客户/联系人/合同/定金/询盘/月度订购 + 周期提醒实体与页面 | `297cde9` |
| 2026-12-16 | SRC-04 BOM + 采购 Mock（YE-08～10）：契约 8 物料 + 3 制造版本(BOM/工序) + MES 5 张采购单与 BOM 快照 + WMS 5 张入库回链；新增 3 个种子测试文件 | `0f31d6c` |
| 2026-12-16 | SRC-05 销售订单补齐（YE-12）：契约新增企微私域店 + 3 张 `EY-LS-*` 订单（回链 CRM 合同/PLM 产品）+ WMS `OUT-LS-001` 待出库单；新增 2 个种子测试文件 | `0f31d6c` |
| 2026-12-16 | SRC-06 订单多条件筛选（YE-18）：后端 7 参数叠加过滤（关键字/渠道/店铺/状态/类型/业务员/日期闭区间）+ 前端渠道-店铺级联与重置；新增 5 个 HTTP 层筛选测试，vue-tsc 通过 | `0f31d6c` |
| 2026-12-16 | SRC-07 财务记账补齐（YE-13）：契约新增 FinanceDocs/FinancePeriods/金额 helper；FIN 种子补 2026-12+2027-01 期间、2 张应收（郭志业定金3万+应收3.4万、李百诚9,700）+ 收付款、5 张应付（3 closed+2 partial）+ 付款凭证，共 14 张平衡凭证按 SourceRef 幂等；新增 5 个种子测试 | `9402677` |
| 2026-12-16 | SRC-08 角色化 BI + 成本核算（YE-19/20）：新建 [FIN_SYSTEM_PLAN.md](../plans/FIN_SYSTEM_PLAN.md)；分录扩展 5 个业务维度列 + 存量库自愈（补表/补列）；3 张成本表 + 契约卷积口径（¥14.25/21.28/19.92）+ COGS 结转；`fin_user_role` 本地角色镜像 + 三类看板与首页角色分流；新增 13 个测试（成本/维度/COGS/角色/BI 数据隔离/自愈），FIN 全量 93 通过，前端 vue-tsc 与构建通过 | `3110948` |
| 2026-12-16 | YE-11 生产流程 + YE-14 端到端校验（用户选择"按 Mock 补生产"）：契约新增 3 张工单 `WO-EY-*` + 12 道工序报工 + 完工入库 `IN-PRD-EY-*`（ID 段 9801+/9901+）+ 李百诚两张出库单 `OUT-LS-002/003` + 物料齐套 helper；采购追加 `PO-EY-006` 贴纸补料（盲盒 500 只需 1,010 张，首批仅 600 张）；MES 新增 `SeedChiChaoWanProduction`、WMS 新增 `SeedChiChaoWanProductionInbound` 并把销售出库改为按契约循环；新增 15 个测试（生产报工/时效指标/幂等/齐套/完工入库/出库覆盖/库存覆盖/端到端链路），MES 169 + WMS 495 + FIN 93 全绿 | `9f6a9b0` |
| 2026-12-16 | FIN Phase 1 补漏：AR/AP 账龄分析与应付付款计划（`FIN_SYSTEM_PLAN.md` 差距矩阵标"Phase 1 补账龄"但实际漏做）。契约固定 4 档账龄桶与 5 档付款计划桶；新增 `AgingService` + `GET /api/ar/aging`、`GET /api/ap/aging`、`GET /api/ap/payment-plan`（复用 `ar:read`/`ap:read` 权限）；`ArApView.vue` 新增账龄分析页签；新增 5 个口径测试（桶边界/未结余额/逾期判定/closed 排除/付款计划分桶），FIN 全量 98 通过、vue-tsc 与构建通过 | `7619ec7` |
| 2026-12-16 | 演示账号与权限：新建易尤集团租户管理员 `yiyi_admin`(UserId=510, RoleId=10, DataScope=2 挂 DeptId=500)——功能权限齐全（全菜单）但 RoleKey 非 admin、不拿通配；李四(UserId=3)追加 `yiyi_sales`(RoleId=11) 业务员角色，保留原 common+editor 不破坏既有语义；契约新增账号常量与管理员 FIN `ceo` 镜像；UMC `DbSeeder.SeedYiYouAccounts` 幂等落地；新增 5 个账号测试，UMC 325 + FIN 98 全绿 | `7619ec7` |
| 2026-12-16 | 跨系统单点登出（见 [CROSS_SYSTEM_LOGOUT.md](../architecture/CROSS_SYSTEM_LOGOUT.md)）：修复「退出 admin 换李四登录后子系统仍显示 admin」。通道 A 前端会话信号——UMC 读写 `umc_session_signal` cookie（host 共享跨端口），11 个子系统 oidcService 比对 signal 与 token.sub 不符即清本地会话；通道 B 服务端 back-channel——UMC 退出撤销全部 OIDC token + HMAC 签名通知 8 后端写撤销缓存，JWT 校验拒绝旧令牌。新增共享组件 3 个 + 各后端端点/注册 + 2 个测试文件；UMC 329 + FIN 100 + 其余 7 模块全绿，11 前端类型检查通过 | `7619ec7` |
| 2026-12-17 | OMS 订单数据范围（行级权限）：修复「李四登录 OMS 能看到全公司订单」。`OmsPermissionService.ScopedUserId()` 以 JWT 角色判定范围（admin/yiyi_admin 全量、`yiyi_sales` 仅本人、其余向后兼容），不依赖 UMC effective-policy（李四多角色按 Min() 会合并成"本部门"）；`OrderService.GetListAsync` 增 `scopeCreatedBy` 服务端强制过滤（覆盖前端 createdBy 传参）；`OrderController` 列表/详情/履约聚合/写操作（支付/下推/预售/取消）统一收紧，越权返回 404；测试工厂支持逗号分隔多角色以模拟真实李四(editor+yiyi_sales)；新增 7 个范围测试，OMS 全量 117 通过 | `361a2f0` |
| 2026-12-17 | PLM 成品/半成品统一产品模型（YE-22，用户选"对齐主流"）：主流 ERP 把成品/半成品统一为物料、靠 ItemType 区分、BOM 自关联；本轮 `Product` 加 `ItemType`(finished/semi_finished，默认 finished 向后兼容)+DbContext 显式映射+存量库列级自愈；契约新增 `SemiFinishedProducts`(3 种白胚，SkuCode=MaterialCode 关联物料，ID 段 9101+)；`SeedSemiFinishedProducts` 幂等播种并回填存量成品 ItemType；产品列表/详情 DTO 带 itemType，`GetListAsync` 支持 itemType 筛选，前端产品列表加类型筛选下拉+名称类型标签；`DEMO_COMPANY_PROFILE.md` 补 8.1.1 节；新增 6 个测试（ItemType/固定 ID/物料关联/幂等/ID 段不重叠/筛选/存量回填），PLM 全量 78 通过、前端 typecheck 通过 | `da49ca3` |
| 2026-12-17 | FIN 凭证数据范围（YE-23，用户报告"李四在 /vouchers 能看到全公司凭证"）：根因同 OMS——李四本地 sales 视角，但 UMC editor 平台角色带 VoucherRead 权限码，VoucherController.List 只校验权限码无服务端行级过滤。修复：`FinPermissionService.GetScopedSalesRepIdAsync`（本地 sales→仅本人，总裁/会计→全量）；`VoucherService.GetListAsync/GetByIdAsync` 增 scopeSalesRepId，按分录 SalesRepId==本人 OR (Source=manual AND CreatedBy==本人) 过滤；VoucherController 列表/详情/反查/过账/作废统一收紧，越权 404。口径与 BI 销售看板一致，不依赖 CreatedBy（seeder 默认写李四）。新增 `VoucherDataScopeTests` 6 项，FIN 全量 106 通过 | `c351305` |
| 2026-12-17 | CRM 跟进提醒补齐（YE-24，销售工作台第 1 步，方案见 `SALES_WORKBENCH_PLAN.md`）：原有仅列表+标记完成，无到期计算与维护，且 `assignedTo` 传参可越权看他人提醒。新增 `FollowUpReminderService`（admin/yiyi_admin 全量可指定负责人、业务员强制本人；到期日/逾期/今日到期/本月完成计算；CRUD）；Controller 增 `/due`、POST/PUT/DELETE，列表/CRUD 全走服务端 scope，越权 404；契约 `AdditionalReminders` + `SeedAdditionalReminders` 幂等补 3 条其他客户提醒（郭志业18日/林美轩25日/星潮28日，独立段 RM-EY-）；前端加新建/编辑/删除弹窗 + 逾期/到期状态标签 + "只看本月待办"。提醒编号改毫秒+随机后缀防同秒并发撞唯一索引。新增 `FollowUpReminderTests` 7 项，CRM 全量 89 通过、vue-tsc 通过 | `b500b28` |
| 2026-12-17 | 正规 CRM 客户治理（YE-25，用户提出归属/私下联系/隐私三问题，参考 DeepSeek 分享的客户管理惯例）：`crm_customer` 加 OwnerUserId/OwnerDeptId/OwnershipType/LifecycleStage/PrivacyLevel/ProtectionUntil/LastFollowUpAt，新增 `crm_customer_access_log` 与 `crm_customer_follow_up`，旧库列级+建表自愈；新增 `CustomerScopeService` 统一 admin/业务员范围与脱敏（他人 private 详情/写操作 404）；`CustomerService` 增查重提示/公海领取退回/明文查看留痕/跟进留痕/管理员审计/到期自动回池；Controller 增 duplicate-check/claim/release/reveal/follow-ups/access-logs；前端客户列表加归属+阶段筛选、查重弹窗、领取/退回、脱敏联系人查看（理由必填）、跟进弹窗，并修复编辑走 create 的旧问题。新增 `CustomerGovernanceTests` 7 项，CRM 全量 **96** 通过、vue-tsc 通过 | `0c9c52d` |
| 2026-12-17 | 李四客户梳理（YE-26，接 YE-25）：契约新增 `CustomerOwnershipTypes`/`CustomerLifecycleStages`/`CustomerPrivacyLevels`/`ProtectionDaysFor`/`SalesRepLiSiDeptId=507`/`LiSiCustomerGovernance`；`CrmDbSeeder.SeedCustomerGovernance` 幂等回填——李四 3 客户设为专属 (won/won/qualified)+restricted+30/60/30 天保护期，其余 CUS-EY/CUS-20260101/CUS-GARM 置公海 (stage=pool)，已领取/已退回的不再覆盖；`DEMO_COMPANY_PROFILE.md` 补 8.10 节客户治理清单 | `0c9c52d` |
| 2026-12-17 | 修复 UMC 登录错误误报与退出登录竞态：`http.ts` unwrap 抛错带上 code/response，登录页正确区分密码错/禁用/限流与网络故障；store 增幂等 `clearSession`，`TopBar` 超时兜底跳转前同步清本地态，避免路由守卫弹回工作台；`LogoutNotifier` token 撤销改单条批量 `ExecuteUpdateAsync`、back-channel 并发通知 + 4 秒总超时，admin 登出 50.9s→0.52s、登出后 `/me`=401、刷新不再恢复登录。UMC 全量 329 通过、vue-tsc 通过 | `f8a838d` |
| 2026-12-17 | CRM 工作台本月待办提醒（YE-27，用户问"能否在 /home 也展示缺货询问提醒"）：`HomeView.vue` 统计卡下方新增「本月待办提醒」卡片，复用 `getFollowUpDue` 服务端范围（李四仅本人、admin 全量），显示逾期/今日到期计数、客户名（拉客户列表映射，remark 兜底）+SKU+每月触发日+动作+状态标签（未到期/今日到期/已逾期/本月已完成/已暂停），有 `crm:customer:manage` 权限可就地「完成」并刷新，右上角「查看全部」跳 `/follow-up`。vue-tsc 零错误，SSO 登录后浏览器实测 5 条提醒正确渲染、无 pageerror | `a39c256` |
| 2026-12-18 | 订单履约状态：WMS 齐套 + MES 排产（YE-28，用户问"订单履约状态：WMS 物料齐套情况、MRP 什么时候排产"）：确认现状履约接口只回 OMS 自写字段、无齐套/排产；按方案 A 编码口径落地——WMS `KittingService`（BOM 卷积含损耗、项数口径齐套率、可用=Quantity−Locked 且排除待检/不良/保税、ProductCode 优先 Spec 兜底），`WmsDbSeeder.SeedMaterialInventoryForKitting` 按采购量给 8 种 MAT-EY 物料播种可用库存并幂等回填存量 Spec 编码，`InternalKittingController`（X-Internal-Secret 鉴权）；MES `ProductionScheduleQueryService`（按 SKU 经 PlmProductId/Spec 前缀反查 MesWorkOrder 时间轴，聚合最早开工/最晚完工+状态，明确无 MRP 运算只答已排产工单），`InternalProductionScheduleController`；OMS 加 `MesBaseUrl` 配置、`FulfillmentEnrichmentService`（IFulfillmentUpstreamClient 抽象 + HTTP+内部密钥 + 3s 超时降级）与 `/order/{id}/fulfillment-detail`（复用订单范围过滤），前端 `OrdersView.vue` 订单详情新增「物料齐套与排产」卡片（齐套率/缺料清单/计划开完工/排产状态，独立取数失败静默降级）。新增测试：WMS 齐套 7 + 端点 2、MES 排产 5 + 端点 2、OMS 聚合 4；全量 WMS 504 / MES 176 / OMS 121 通过 + OMS vue-tsc 零错误 | `bf5859f` |
| 2026-12-18 | 履约链路可查性修复（YE-29，用户反馈"整条链路现在还是乱糟糟的"）：库存页 `dimensionText` 在 `(available,none)` 时回退到 `unknown` → 改为优先显示质量维度标签；库存页新增「齐套检查」按钮与弹窗（`KittingCheckController` 登录态 `/api/kitting/check`，成品 SKU + 数量 → 齐套率/满足项数/结论/物料明细/口径说明）；WMS `OutboundService.GetListAsync` 加 `keyword`（单号/收货方/备注）+ 出库页搜索框；MES `WorkOrderService.GetListAsync` 加 `keyword`（工单号/商品名/SKU）+ 工单页搜索框与「工序报工」弹窗（`/api/workorder/{id}` 4 道工序含合格/不良/返工/操作工/停机）；MES 排产相关表全空 → 新增 `MesDbSeeder.SeedChiChaoWanScheduling`（4 资源 + 160 日历 + 3 生产订单 + 12 任务 + 3 已发布计划 + 12 时段），`SchedulingBoardView.vue` 当前日无计划时向未来 90 天定位最早有排产的日期；新增测试 `KittingCheckAndOutboundSearchTests` 3 项、`SchedulingSeedAndWorkOrderSearchTests` 3 项，全量 WMS 507 / MES 179 通过，WMS/MES `vue-tsc` 通过；整套重启后运行库已确认落库 3 计划/12 时段 | `6584ea6` |
| 2026-12-18 | 工单状态纠偏 + CRM 销售流程看板（YE-30，用户指出 WO-EY-001「已完成」状态错误并要求 CRM 销售人员看板可实时刷新、聚合、异常跳转）：三张 WO-EY 契约改为 `scheduled`（已排产待开工，计划 12-28 开工；完工数 0、无实际起止/时效、工序为待开始计划工序、操作工为计划指派），MES 种子与 `ReconcileChiChaoWanWorkOrderState` 存量库自愈（旧 completed → scheduled、生产订单 released、任务 pending）、`StartAsync` 接受 scheduled；WMS 完工入库仅对 completed 工单生成（当前无入库单，出库单保持 pending）；CRM 新增 `SalesWorkbenchService`/`SalesWorkbenchController`（`GET /api/sales-workbench`，按当前用户 scope：管理员全量、业务员 createdBy=本人）；上游新增 OMS `GET /api/internal/orders`、WMS `GET /api/internal/outbound-status`，复用 WMS `/api/internal/kitting` 与 MES `/api/internal/production-schedule`，均 X-Internal-Secret + 3s 超时降级；前端 CRM `/sales-workbench`（五步流程卡片、刷新按钮、更新时间、缺料明细表、异常条带跳转链接、快捷入口），UMC `BusinessMenuSeeder` 增量补菜单，OMS/WMS/MES 页面支持 `?keyword=` 路由预填。测试：CRM 新增 7 项、MES 新增自愈 1 项并更新 4 项、WMS 更新 5 项；全量 WMS 507 / MES 180 / OMS 121 / CRM 102 / UMC 329 通过，四端 vue-tsc 通过 | `6584ea6` |
| 2026-12-18 | 货款动向（YE-31，用户问"有多少定金、有多少已结单，本月/本季度/半年/上年的成交量"）：契约新增 `PaymentTypes`（deposit/balance/full）与 `SalesWindows`（本月/本季度/半年=含本月近 6 个自然月/上年，区间左闭右开）；FIN 收款单加 `PaymentType`（存量列自愈 + 郭志业定金 RCP-LS-001 回填 deposit），新增 `PaymentMovementService` 聚合定金 30,000（1 笔）/已结单 9,700（1 单 AR-LS-003）/待收 4,000（AR-LS-001）与四窗口成交量（按应收发票日期：本月/本季度/半年 43,700、2 单，上年 0；回款按收款日期 39,700），范围经应收凭证分录 SalesRepId 隔离（业务员仅本人、管理员全量）；新增内部接口 `GET /api/internal/payment-movement` 与公开 `GET /api/bi/payment-movement`；CRM 工作台上游接入 FIN（3s 超时独立降级）、响应 `payments` 区块与前端「货款动向」卡片/四窗口/明细，`CrmPayment` 同步加 `PaymentType` 并回填（定金/首付尾款/全款）；测试 FIN 新增 6 项（112）、CRM 新增 4 项（106）；CRM vue-tsc 通过 | `6584ea6` |
| 2026-12-18 | 跨系统登录回跳与 CRM 上游超时/库存页加载修复（用户反馈"未登录跳转后回到首页"、CRM 报 `The operation was canceled.`、库存列表一直加载中）：WMS/MES/CRM/OMS/FIN/HRM/PLM/OA Web/OA H5/客户·供应商门户统一改为路由守卫带 `redirect=to.fullPath` → 登录页传入 OIDC `state.returnTo` → 回调页白名单回跳原页面（拒绝 `//`、`/login`、`/callback`，PLM 默认 `/plm/product`、其余 `/home`）；UMC Web/H5 自有登录同样支持 `redirect` query，OA Web 弃用旧 `sessionStorage.oa_redirect`；WMS `utils/http.ts` 加 15s 超时、`InventoryView.vue` 加错误提示与重试避免永久「加载中」；CRM `SalesWorkbenchService` 各上游 `OperationCanceledException` 转中文超时提示；另排查出孤儿 gateway 占用 22214 导致 wms-api 启动失败，已清理遗留进程（非代码改动）。11 个前端 `vue-tsc --noEmit` 通过 | `6584ea6` |
| 2026-12-18 | 集团账号跟进日志（YE-32，用户反馈"销售每天跟进后，集团账号缺少跟进日志"）：根因有两处——周期性跟进提醒点「完成」只写 `LastDoneMonth` 不写跟进日志；集团账号没有跨客户日志入口。修复：`FollowUpReminderService.MarkDoneAsync` 首次完成同步写 `crm_customer_follow_up`（Source=reminder）与 `crm_customer_access_log`，更新客户 `LastFollowUpAt`，同月重复点完成不重复留痕；`CrmCustomerFollowUp` 增 `Source`/`CreatedByName`（存量列自愈），客户详情登记也记录来源与记录人；新增 `GET /api/customer/follow-up-log`（仅 admin / yiyi_admin，按负责人/客户/时间/关键字筛选，最多 500 条）与 CRM `/follow-up-log` 页面、UMC 菜单 81008。CRM 全量 108 项通过、vue-tsc 通过；UMC 单测复跑通过 | `26be196` |
| 2026-12-19 | 报价管理 P0~P3 全量落地（YE-33，用户要求"P0 到 P3 全做，别做一半"）：先修 5 项现存缺陷（状态枚举前后端不一致、列表关键字静默失效、inquiryCode 缺失、无询盘报价客户名为空、总价增量累加）；生命周期改为 草稿/激活/已取代/关闭 + 审批子状态（none/auto_passed/pending/approved/rejected），旧 submit/confirm 端点保留旧语义兼容；版本链 RootQuoteId/RevisionNo + 修订生成新草稿、原版 superseded 保留；价目表三表 + 折扣权限矩阵 + 审批规则表 + 审批日志 + 解锁日志，取价快照（标准价/折扣/成本/毛利）冻结；`PricingService` 按客户维度匹配价目表（客户专属>类型+等级>类型>默认），`precheck` 三段式回答"能不能报/按什么价报/需要谁批"；规则内自动通过、超限调 OA 真实审批（模板 53，不可达降级为本地待审批）；合同明细 `PriceLocked` 默认 true、改价需 reason 解锁并留痕；OMS 内部下单 `POST /api/internal/quote-order`（X-Internal-Secret）；CRM `/quote/:id` 工作台 + `/pricing/rules` 规则页 + UMC 菜单 81009；存量库 `EnsureQuoteSchema` 列/表自愈 + 状态迁移幂等。测试：CRM 117（新增 9）、OMS 124（新增 3）、OA 160、UMC 329 全绿，CRM vue-tsc 通过，含旧库迁移冒烟测试 | `2f8064a` |
| 2026-12-20 | 盲盒采购询价 P0~P3（YE-34，SRC-10）：采购李梅、MC 黄建伟 场景落地——MES 新增 8 张表（`mes_rfq`/`mes_rfq_item`/`mes_rfq_quote`/`mes_rfq_quote_line`/`mes_rfq_quote_tier`/`mes_tooling`/`mes_purchase_milestone`/`mes_iqc_inspection`）与 7 个服务/控制器：RFQ 报价拆项（素体/喷漆移印/模具/包装）+ 阶梯价（≤500/501-2000/2001-5000/>5000）+ 比价看板 + 定标转 PO（带规格与首单量取价）；模具台账（归属/寿命/摊销）；交期里程碑（开模→泥样→注塑→上色→组装→包装）；IQC 来料检验（不良类型/处置）；供应商绩效（交期达成率/质量合格率/异常次数）；UMC 新增 `limei`(511, `yiyi_buyer`) 与 `huangjianwei`(512, `yiyi_mc`) 账号+角色+MES 菜单；MES 前端新增 `/rfq`、`/rfq/:id`、`/buyer-workbench`、`/mc-workbench`、`/tooling`、`/iqc`、`/supplier-scorecard`；详见 `PROCUREMENT_RFQ_PLAN.md` | 待验收后提交 |
| 2026-12-21 | 整合采购李梅 / MC 黄建伟「生肖系列盲盒」业务颗粒度到需求文档（SRC-10 / YE-34 详解）：§3 新增「第三批补充」——拆 BOM 分品类报价维度、模具归属（最大价格变量）、南航文创招标参考、询价三问 + 阶梯价（云南空港 23.75→17.75）、交期跟催工序与异常闭环、三单匹配 + 台账口径、三家比价示例表与长期成本反超判断、双工作台映射；与 YE-34 功能摘要互补，不新增需求项 | — |
| 2026-12-21 | 生产仓五大环节 + 看板（YE-35，SRC-11，仓库主管蔡明）：WMS 新增 12 实体（上架任务/拣选波次+行/线边规则/JIT 补料/退料单+行/余料台账/循环盘点+行/库存调整+行）+ 7 服务/控制器（Putaway/ProductionPicking/LineSide/MaterialReturn/Remnant/CycleCount/ProductionBoard）+ `wms:production:manage` 权限（读全员开放、写门禁）；契约 `DemoCompanyProfile.ProductionWarehouse`（WH-003 八库位 + WH-EY-LS 线边仓四工位 + CM- 段单据快照）+ `WmsDbSeeder.SeedCaiMingProductionWarehouse` 幂等（守护三款工单齐套 rate=1）；UMC `caiming`(513)/`yiyi_warehouse`(RoleId=14) + 生产仓菜单组 20111/菜单 21101-21106/按钮 22101；WMS 前端 `/production-board` 看板 + 五作业页（PDA 扫码模拟对话框、拦截红色高亮）+ 路由/子菜单；新增测试 35 项（服务 25 + 端点 10 含蔡明全天五环节 E2E）；§3 新增「第三批补充：生产仓」业务颗粒度详解；DEMO_COMPANY_PROFILE 补 8.11 节 | 待验收后提交 |
| 2026-12-22 | §3「生产仓五大环节业务场景详解」补「案例实录：蔡明的一天」——按 08:30 看板 → 09:00 收货上架（短装 20 拍照留证 / 扫错库位拦截）→ 10:30 齐套发料（余料优先预占 / 漏扫不放行）→ 13:00 线边 JIT（30<Min50 补到 200 / 扫错工位拦截）→ 14:30 退料闭环（超耗 −5.3 必填原因 / 余料赋码）→ 16:00 循环盘点（−2 差异必选原因 / 连续两天差异预警）→ 日终流水追溯，时间线串联五大环节、数值取自 CM- 种子快照，与 YE-34 采购案例叙事风格对齐 | — |
| 2026-12-22 | YE-36：易尤案例人员与业务落入 OA。用户指出 OA 只有章鱼科技旧数据、缺易尤案例用户数据，核查属实（oa_sync_user 无 510-513、oa_dept 无 500 段）。`OaDbSeeder.SeedYiYouOaCases` 幂等补组织树/账号岗位/花名册/审批/公告/考勤/会议，按业务键判重并让位误占 511-513 的测试残留；`OaPermissions` 增 `yiyi_oa_admin`/`yiyi_oa_user` 专属角色与既有审批角色隔离；通讯录测试「两家公司」改「三家公司」；新增 3 项种子测试，OA 全量 166 绿。需求文档补 YE-36 行、OA 联动小节、进度 36 项 | 待验收后提交 |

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
| 2 | `plm_material` / `plm_manufacturing_version` / `plm_manufacturing_bom_item` / `plm_manufacturing_operation` | PLM | ✅ 补数据（8 物料 + 3 版本 + BOM/工序） | SRC-04 Mock | S |
| 3 | `mes_product` / `mes_bom` / `mes_bom_item` | MES | ✅ 补数据（MES 侧 BOM 快照，ProductCode=SkuCode） | 同上 | S |
| 4 | `mes_supplier` | MES | 已加 `Category`，补关联（供应商↔品类） | 无需新增 | — |
| 5 | `mes_purchase_order` / `mes_purchase_item` | MES | ✅ 补数据（6 张 PO→供应商→入库单） | SRC-04 Mock + 生产齐套追加 | S |
| 6 | `mes_work_order` / `mes_work_order_process` | MES | ✅ 补数据（3 张工单 + 12 道工序报工，YE-11） | 工序流程（Mock） | M |
| 7 | `wms_inbound_order` / `wms_inbound_item` | WMS | ✅ 补数据（6 张采购入库 + 3 张完工入库） | 随 5、6 派生 | S |
| 8 | `oms_sku_mapping` | OMS | ✅ 补数据（平台 SKU→PLM SKU，已有 13 条） | 各平台 SKU | S |
| 9 | `oms_order` / `oms_order_item` | OMS | ✅ 补数据（3 张 `EY-LS-*` 订单，回链 CRM 合同） | SRC-03 数字 + SRC-05 Mock | S |
| 10 | `wms_outbound_order` / `wms_outbound_item` | WMS | ✅ 补数据（`OUT-LS-001/002/003` 三张待出库） | 随 9 派生 | S |
| 11 | `fin_ar_invoice` / `fin_ap_invoice` / `fin_voucher` / `fin_voucher_entry` / `fin_ar_receipt` / `fin_ap_payment` / `fin_period` | FIN | ✅ 补数据（2 应收 + 6 应付 + 16 平衡凭证；补 2026-12/2027-01 期间） | SRC-07 Mock | S |
| 12 | `DemoCompanyProfile.cs`（生产链路 + 端到端校验） | Common | ✅ 扩展契约（工单/报工/完工入库/出库 + 齐套 helper + 链路测试，YE-14） | Mock | M |
| 13 | `fin_voucher_entry`（+5 维度列） | FIN | ✅ **加 5 列** `CustomerId`/`SalesRepId`/`ProductId`/`ChannelId`/`ContractId` + 存量库自愈 + 维度回填 | SRC-08 | M |
| 14 | `fin_cost_object` / `fin_product_cost` / `fin_cost_component` | FIN | ✅ **新建 3 表** + 卷积服务 + 成本页 | SRC-08 | L |
| 15 | `fin_user_role` | FIN | ✅ **新建表**（本地角色镜像）+ 权限接入 `GetLocalRolesAsync` | SRC-08 | S |

**第三批进度**：15 组表改动 **全部完成**。前 12 组为纯幂等补数据；SRC-08 起引入 **5 处加列 + 4 张新表**（业务维度、成本核算、角色镜像），并配套存量库自愈；YE-11/14 补齐生产工单、报工、完工入库与端到端链路测试。**20 项需求全部收口，无待补项。**

### C. 明确不需要改的表

- `wms_inventory` / `wms_location` / `wms_warehouse`：通用仓架构刚重构完（v1.5.5 阶段 3.x），直接复用。
- `fin_account` / `fin_period` / `fin_profit_center` / `fin_organization`：财务主数据已就绪。
- 跨境 WMS 全套表（`wms_customs_*` / `wms_bonded_ledger` 等）：已有 `DemoScenarioCatalog` 三条链路，易潮玩国内/私域链路独立补，不碰跨境。

---

## 附：状态更新约定

每完成一条需求，更新本文件的"状态"列与"变更记录"表（含提交号），并在 `.workbuddy/memory/YYYY-MM-DD.md` 追加工作日志。数据与业务键的变更须同步到 [DEMO_COMPANY_PROFILE.md](./DEMO_COMPANY_PROFILE.md) 与 `DemoCompanyProfile.cs`，保持单一真相源。

**生效方式**：所有演示数据由各模块 `DbSeeder` 在服务启动时幂等落地（业务键判重，重复启动不产生脏数据）；新增种子后需**重启对应服务**才能在页面看到。本次财务批次对应 FIN 服务；此前 OMS/WMS/PLM/MES 批次同理；生产批次对应 **MES + WMS** 两个服务（工单/报工在 MES，完工入库与新增出库单在 WMS）；演示账号批次对应 **UMC + FIN** 两个服务（账号/角色/菜单授权在 UMC，管理员 ceo 视角镜像在 FIN）。
