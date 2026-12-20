# 跨境 WMS · P0 执行清单（阶段一，14 项）

> **范围**：从 [CROSS_BORDER_WMS.md](../requirements/CROSS_BORDER_WMS.md) 执行顺序表抽出 **P0（序号 1–14）**，作为阶段一独立执行清单。
> **目标**：仿真状态下打通「跨境平台订单 → 选仓 → 出库 → 国际面单 → 轨迹回传」全链路，且保税/完税库存不串账。
> **状态**：实现进度见下方「任务清单」。**P1（20 项）/ P2（8 项）及所有既有 roadmap 仍后置**；P18/MySQL 迁移排在所有事项最后。
> **技术约定**：在现有 `OctopusWMS` 内扩展，复用 ADR-007 列级自愈与 SQLite；平台/物流/清关一律先给 `simulated` 实现，无凭证可跑通；不引入 MySQL、不新建第二套库存账；提交时排除 8 个历史坏 `package-lock.json`。

---

## 任务清单（勾选版）

> 已完成项打 `[x]`，未开始 `[ ]`。代码交付以各批验收门禁为准。

**已完成**
- [x] 修复 WMS 库存查询字段缺失 bug（提交 `4ff21c1`，3 文件 / +94 -8）
- [x] 整理跨境 WMS 功能清单 42 项（`CROSS_BORDER_WMS.md`）
- [x] 42 项按优先级 + 依赖排执行顺序（序号 1–42，脚本校验通过）
- [x] P0 14 项拆成独立执行清单（本文档）
- [x] 既有 roadmap / FR 待办整体后置（ROADMAP / FEATURE_GAPS / TODO 顶部声明）
- [x] 各栏目案例数据初始化 + 写入规则（`.claude/rules/seed-data.md`；`SeedDataTests` 13 项验收；WMS 100/100）

**B1 · 数据底座**
- [x] CB-01 跨境仓域模型（实体字段 + ADR-007 自愈 + API 筛选 + 前端筛选 + 测试）
- [x] CB-02 商品跨境档案（`wms_customs_product` + PLM 联动 + 缺 HS Code 拦截 + 测试）
- [x] CB-03 平台 SKU 映射与条码（`wms_sku_mapping` + CRUD + 前端 + 测试）
- [x] CB-41 仿真沙箱（三组 simulated 契约 + 诊断端点 + 配置开关）
- [x] B1 验收门禁（WMS 后端 66/66 + 前端构建通过）

**B2 · 头程与库存账**
- [x] CB-07 头程运输单（`wms_headway_shipment` + 状态机 + 列表页）
- [x] CB-10 ASN 预约到货与差异收货（`wms_asn` + `wms_receiving_diff` + 扩展入库单）
- [x] CB-11 保税/完税库存分账（★ `StockType` + `wms_bonded_ledger` + 禁止混用）
- [x] CB-13 多仓统一库存视图（聚合口径 + `cross-border-view` API + 前端）
- [x] CB-14 库内移动/冻结/盘点复用（补 `StockType` 维度）
- [x] B2 验收门禁（WMS 后端 87/87 + 前端构建，两类库存不串账）

**B3 · 履约闭环**
- [x] CB-18 跨境平台订单接入（Amazon/Shopify/TikTok/Temu 仿真 adapter；OMS 67/67）
- [x] CB-19 履约路由规则（★ `wms_fulfillment_rule` + `FulfillmentRouteService` + 审计；WMS 104/104）
- [x] CB-20 出库执行扩展（申报快照 + 打包称重 + 多包裹；WMS 106/106）
- [x] CB-21 国际面单与物流商（`wms_shipping_label` + 仿真面单 + tracking；WMS 109/109）
- [x] CB-42 测试门禁与文档（端到端链路 + 全平台测试 + 文档勾选；WMS 111/111 + OMS 67/67 + 前端构建）
- [x] B3 验收门禁（阶段一完成，才允许进 P1）

**后续（暂不排期）**
- [ ] P1 · 20 项（轨迹 / 报关 / 税费 / 退货 / 计费 / 看板等）
- [ ] P2 · 8 项（i18n / FBA / 成本利润 / 门户等）
- [ ] P18 / MySQL 迁移（永远最后）

---

## 一、总览

| 序号 | 编号 | 交付主题 | 方式 | 前置 | 批次 |
|---:|---|---|:---:|---|:---:|
| 1 | CB-01 | 跨境仓域模型 | 扩展 | — | B1 |
| 2 | CB-02 | 商品跨境档案 | 扩展 | —（PLM 联动） | B1 |
| 3 | CB-03 | 平台 SKU 映射与条码 | 新建 | CB-02 | B1 |
| 4 | CB-41 | 仿真沙箱（横切底座） | 扩展 | — | B1 |
| 5 | CB-07 | 头程运输单 | 新建 | CB-01 | B2 |
| 6 | CB-10 | ASN 预约到货与差异收货 | 扩展 | CB-01, CB-07 | B2 |
| 7 | CB-11 | 保税/完税库存分账 | 新建 | CB-10 | B2 |
| 8 | CB-13 | 多仓统一库存视图 | 扩展 | CB-11 | B2 |
| 9 | CB-14 | 库内移动/冻结/盘点 | 复用 | CB-11, CB-13 | B2 |
| 10 | CB-18 | 跨境平台订单接入 | 扩展 | CB-01, CB-03, CB-41 | B3 |
| 11 | CB-19 | 履约路由规则 | 新建 | CB-13, CB-18 | B3 |
| 12 | CB-20 | 波次/拣货/复核/打包/称重 | 扩展 | CB-19, CB-02 | B3 |
| 13 | CB-21 | 国际面单与物流商 | 新建 | CB-20, CB-41 | B3 |
| 14 | CB-42 | 测试门禁与文档（阶段验收） | 扩展 | 横切，随各项配套 | B3 |

**可并行**：1 / 2 / 4 无前置，可同时开工；其余必须按序。

---

## 二、执行项明细

### B1 · 数据底座（1–4）

#### 1. ✅ CB-01 跨境仓域模型
- **交付**：`wms_warehouse` 加列 `WarehouseType`（bonded / overseas / fba / domestic / 3pl）、`CountryCode`、`CurrencyCode`、`TimeZone`、`CustomsRegime`、`EoriNo`、`VatNo`；ADR-007 自愈补列；`WarehouseController` 列表/详情返回新字段，前端 `WarehouseListView.vue` 增加仓类型与国家筛选。
- **验收**：可新建一个「美国海外仓（USD / America-Los_Angeles）」和一个「保税仓（CNY / 1210）」；旧仓库数据不受影响；仓库列表能按国家/类型过滤；`WmsTestFactory` 相关测试全绿。

#### 2. ✅ CB-02 商品跨境档案
- **交付**：新增 `WmsCustomsProduct` 实体 / `wms_customs_products` 表（ADR-007 建表自愈）、`CustomsProductService` + `CustomsProductController`（CRUD + `POST /validate` 申报完整性校验）；WMS.Web 新增「商品跨境档案」页与菜单，可维护 HS Code / 中英文申报名 / 原产地 / 重量体积 / 电池危险品标识。
- **验收**：为一个 SKU 录入 HS Code、申报品名、原产地、重量体积；`POST /validate` 对缺档案、缺 HS Code、缺英文申报名、申报价值或毛重非正数的商品逐项返回错误；54 项后端测试 + 前端构建全绿。
- **备注**：PLM 是独立数据库，不做跨库直写；通过 `PlmProductId` 逻辑关联，由 WMS 侧统一维护申报档案。字段变更操作日志留待 FR-12 既有审计链路覆盖（本项未单独落审计表）。

#### 3. ✅ CB-03 平台 SKU 映射与条码
- **交付**：`WmsSkuMapping` 实体 / `wms_sku_mapping` 表（ADR-007 建表自愈，唯一键 `Platform+ShopId+PlatformSku`）、`SkuMappingService` + `SkuMappingController`（CRUD、`GET /resolve`、`POST /expand`）；WMS.Web 新增「平台 SKU 映射」页与菜单，含拉单解析自测。
- **验收**：同一本库 SKU 已绑 Amazon ASIN 与 Shopify SKU；`resolve` 按店铺专属优先、全店通用兜底；`expand` 把套装 `ASIN-BUNDLE-2 ×3` 展开为 6 件本库 SKU 并报告未匹配项；重复映射由唯一索引拒绝。新增 7 项测试，WMS 61/61 全绿 + 前端构建通过。
- **备注**：页面落在 WMS.Web（本清单主体是跨境 WMS），OMS 拉单侧可直接调 `/api/sku-mappings/resolve` 与 `/expand`。

#### 4. ✅ CB-41 仿真沙箱
- **交付**：`OctopusWMS.Api/CrossBorder/` 下三组契约（`IChannelAdapter` / `IShippingProvider` / `ICustomsProvider`）+ `Simulated*` 确定性实现 + `Live*` 显式失败占位实现；`GET /api/cross-border/diagnostics` 返回模式/实现/就绪状态；联调端点 `GET /orders`、`POST /label`、`POST /declaration`；`CrossBorder:Mode` 默认 `simulated`，`FailChannel/FailShipping/FailCustoms` 可注入失败。
- **验收**：5 项测试通过——默认诊断三组件均为 simulated；同一输入两次拉单/面单结果完全一致；失败注入从三个 provider 抛出 `InvalidOperationException`；切到 `live` 后诊断显示 live/未就绪且调用抛 `NotSupportedException`。提供者按 Options 在解析时选择，配置覆盖即时生效。
- **说明**：此项必须先于 CB-18 / CB-21 完成，否则后续接入要返工。

> **B1 验收点（已通过）**：跨境仓、商品申报档案、SKU 映射均可通过页面维护；`simulated` 契约定稿、无凭证可跑单测；WMS 后端 **66/66** 全绿、WMS.Web 构建通过。8 个历史坏 `package-lock` 已恢复且未进入变更。

---

### B2 · 头程与库存账（5–9）

#### 5. ✅ CB-07 头程运输单
- **交付**：`WmsHeadwayShipment` / `WmsHeadwayItem` + `wms_headway_shipment` / `wms_headway_item`（ADR-007 建表自愈）；`HeadwayService` + `HeadwayController`（CRUD、`GET /transitions`、`PUT /{id}/status`）；WMS.Web「头程运输单」页/菜单，含按状态自动渲染流转按钮。
- **验收**：状态机 `planned → departed → in_transit → arrived → customs → closed`（前期可 `cancelled`），非法跃迁返回 400 且不落库；一票可挂多 SKU 明细；列表显示提单/装箱单、ETA 与件毛重。新增 5 项测试，WMS 71/71 全绿 + 前端构建通过。

#### 6. ✅ CB-10 ASN 预约到货与差异收货
- **交付**：`WmsAsn` / `WmsAsnItem` / `WmsReceivingDiff` + 三张表（ADR-007 建表自愈）、`AsnService` + `AsnController`（预约→到港→生成入库→登记实收→差异确认→过账）；扩展 `WmsInboundOrder.AsnId`；WMS.Web「ASN 预约到货」页含实收登记与差异确认面板。
- **验收**：到港后生成入库单；短装/溢装/破损生成待确认差异且**确认前库存不变**，接受实收按实收量过账、驳回按预期量过账；新增 5 项测试，WMS 76/76 全绿 + 前端构建通过。
- **坑**：EF 查询看不到刚 `Add` 未 Save 的 Added 实体，差异挂起判断必须用本地计数；状态字段变更也须先 Save 再 Count，否则误判有待处理差异。

#### 7. ✅ CB-11 保税/完税库存分账 ★关键
- **交付**：`WmsInventory` / 入库单 / 出库单 / 调拨单加 `StockType`（ADR-007 自愈）；新增 `WmsBondedLedger` / `wms_bonded_ledger`；`StockLedgerService` 作为**唯一库存增减入口**（按 StockType 定位、不跨属性合并、负库存拦截、同步写流水）；重构入库/ASN/出库/调整/移库/调拨全部走该入口；`GET /api/stock-ledger` + `GET /types`；库存页加属性列与筛选，新增「库存流水账」页。
- **验收**：同仓同 SKU 的 bonded 与 duty_paid 是两条独立库存；保税出库只扣保税库存、完税库存不动；保税入库流水带监管方式 1210 与结存；超扣调整被拒且不改库存。新增 5 项测试，WMS 81/81 全绿 + 前端构建通过。
- **坑**：`FindAsync` 若只按 PlmProductId 定位会把同名不同商品串到同一条库存，必须同时匹配商品名；出库按 PLM 号取库存时同样要加商品名约束，否则会误扣其他 SKU 的属性库存。

#### 8. ✅ CB-13 多仓统一库存视图
- **交付**：`CrossBorderStockService` + `GET /api/inventory/cross-border-view`，按「国家 + 仓 + 货主 + StockType」汇总可售/占用/在途/合计；头程 `departed|in_transit` 明细按目的仓与 ASN 库存属性归属；WMS.Web「跨境库存总览」页，支持国家/仓型/属性/关键字筛选。
- **验收**：种子在途 800 件在美西海外仓单列，`availableQty=0`、`totalQty=800`；筛选条件对在途行同样生效。新增 3 项测试，WMS 84/84 全绿 + 前端构建通过。
- **坑**：在途行是后补进结果集的，筛选必须在最终集合上再应用一次，否则按国家筛选会漏出在途行。

#### 9. ✅ CB-14 库内移动/冻结/盘点（复用）
- **交付**：`MovementService` 的移库/调拨按 StockType 定位并写流水；`WmsStocktake`/`WmsStocktakeItem` 加 StockType（ADR-007），盘点只覆盖指定属性，新增 `PUT /api/stocktake/{id}/apply-diff` 按属性过账盈亏并留痕；`PUT /api/inventory/{id}/freeze` 冻结/解冻占用量（不得超过库存量）；盘点页加属性筛选、创建弹窗与差异过账按钮。
- **验收**：保税盘点只含保税明细；差异 -2 过账后保税 10→8、完税 5 不变，流水记录 `STOCKTAKE -2`；冻结 4 后可用减少 4，超量冻结被拒。新增 3 项测试，WMS **87/87** 全绿 + 前端构建通过。

> **B2 验收点（已通过）**：头程单 → ASN 到货 → 保税/完税分账 → 多仓库存视图可查，**两类库存不串账**；WMS 后端 44 → 87 项全绿，WMS.Web 构建通过；8 个历史坏 `package-lock` 全部恢复未提交。下一步 B3：CB-18 → CB-19 → CB-20 → CB-21 → CB-42。

---

### B3 · 履约闭环（10–14）

#### 10. ✅ CB-18 跨境平台订单接入
- **交付**：OMS `ChannelAdapterFactory` 新增 Amazon SP-API / Shopify / TikTok Shop / Temu 的 `simulated` adapter（派生 `SimulatedChannelAdapter`）；`oms_order` 加 `DestinationCountry`、`CurrencyCode`、`PlatformOrderNo`；拉单时按 CB-03 映射解析 SKU。
- **验收**：仿真拉单可生成带目的国与币种的跨境订单，未映射 SKU 明确报错并落异常单；`GET /api/channel-sync/adapters` 诊断能识别新渠道为 `simulated`；OMS 现有 61 项测试不回归。

#### 11. ✅ CB-19 履约路由规则 ★关键
- **交付**：`wms_fulfillment_rule`（目的国、仓型、优先级、时效/运费/税费权重、启停）+ `FulfillmentRouteService`（按候选仓库存、时效、成本打分选仓）+ 选仓审计（规则命中、候选仓、落选原因）。
- **验收**：同一美国订单在「美西海外仓有货 / 保税仓有货」时按规则命中美西仓；候选仓全部无货时返回明确结果而非静默下单；规则变更留审计，非法转移/绕过被拒。

#### 12. ✅ CB-20 出库执行扩展
- **交付**：`WmsOutboundOrder/Item` 加 `DeclareInfoJson`（申报要素快照）、`PackageWeight`、`PackageVolume`、`ParcelCount`；打包/称重端点；波次与复核流程补跨境字段校验。
- **验收**：出库单携带申报快照与实重体积；缺 HS Code 或申报价值不得出库；多包裹拆包能正确分摊重量与明细；现有出库流程回归通过。

#### 13. ✅ CB-21 国际面单与物流商
- **交付**：`IShippingProvider` 仿真实现 + `wms_shipping_label`（`LabelNo`、`TrackingNo`、`Carrier`、`CustomsDocsJson`、`Status`）；面单生成端点（带申报信息）；渠道分区计价留接口（P1 计费再实现）。
- **验收**：出库后能生成仿真国际面单与 tracking 号；报关信息随单写入；无凭证可跑通；面单与出库单一一对应且可查询。

#### 14. ✅ CB-42 测试门禁与文档（阶段验收）
- **交付**：每项 CB 配套集成测试（沿用 xUnit + `WmsTestFactory`）；WMS.Web `vue-tsc + vite build` 通过；`CROSS_BORDER_WMS.md` 与本清单同步勾选状态；ADR-007 自愈验证新表/新列在旧库上自动补齐。
- **验收**：**B3 门禁**——仿真订单从拉单 → 选仓 → 出库 → 国际面单 → 轨迹回传全链路端到端测试通过；全平台 11 个后端套件全绿；8 个历史坏 lock 未被改写或提交。

> **B3 验收点（阶段一完成）**：全链路打通，保税/完税不串账，测试门禁全绿。此时才允许进入 P1。

---

## 三、执行约束

1. **顺序**：1–4 可并行，5–13 严格按序，14 贯穿全程并在 B3 收口。
2. **每批交付**：代码 + 集成测试 + 前端页面（如有）+ 文档勾选，一次一批，不跨批混做。
3. **数据兼容**：所有新列/新表走 ADR-007 列级自愈，旧库重启后自动补齐，不写手工迁移脚本。
4. **案例数据**：每个栏目必须有可演示案例数据，按唯一业务键幂等补种、存量库也能补齐、不污染既有测试断言；详见 `.claude/rules/seed-data.md`，由 `SeedDataTests` 验收。
5. **提交纪律**：默认不提交；用户明确说「提交」才提交，且排除 8 个 `package-lock.json`；P18/MySQL 不触碰。
6. **凭证**：真实平台/物流 API 接入不在 P0 范围，凭证到位后放入 P1。

---

## 四、进度记录

| 批次 | 项 | 状态 | 完成时间 | 备注 |
|---|---|:---:|---|---|
| B1 | 1–4 | ✅ 完成 | 2026-12-01 | WMS 66/66 + 前端构建 |
| B2 | 5–9 | ✅ 完成 | 2026-12-02 | WMS 87/87 + 前端构建 |
| B3 | 10–14 | ✅ 完成 | 2026-12-02 | WMS 111/111 + OMS 67/67 + 前端构建，端到端全链路通过，阶段一验收门禁达成交付 |
