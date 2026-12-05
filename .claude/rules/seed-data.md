# 案例数据（Seed Data）规则

> 适用范围：OctopusERP 所有带前端列表页的业务模块，优先 WMS / OMS。
> 本规则与 ADR-007（列级自愈）配套：ADR-007 保证表结构能升级，本规则保证每个栏目打开即有可看的案例数据。

---

## 一、硬规则

1. **每个栏目必须有案例数据**：任何出现在前端侧边菜单/路由里的列表页，打开时必须至少有一条可演示记录。空表栏目视为未完成。
2. **演示数据幂等补种**：种子按唯一业务键（单号 / 编码 / 业务键）判断存在性，重复执行不重复插入；不得依赖"整表为空"作为唯一判断。
3. **存量库必须可补种**：新增栏目/新表的数据补种必须放在 seeder 的早退判断之前（或以独立方法在早退后调用），保证已有数据库重启后也能看到新案例。
4. **不得污染既有断言**：演示数据使用独立编号段与独立业务主键，禁止复用既有测试精确断言所依赖的 ID/数量/汇总值。
5. **演示数据自包含**：演示单据之间的关联（如 ASN → 差异、库存 → 流水）必须全部由演示数据自身提供，不得依赖基础种子是否执行。
6. **余额与状态自洽**：流水账的 `BalanceAfter` 必须与示例库存数量对得上；差异单状态与实收数量一致；在途数量与头程单状态一致。
7. **禁止硬编码自增主键**：不得写 `InventoryId = 5` / `AsnId = 3` / `WarehouseId = 7` 这类固定主键。存量库可能已占用这些 ID，会撞 `UNIQUE constraint failed` 并使整批 `SaveChanges` 回滚，导致服务启动即崩溃。主键一律交给数据库自增，业务标识用仓号/单号/编码/PLM ID 判定。

8. **跨系统引用必须关联真实主数据**：演示数据引用其他系统（PLM / OMS / MES 等）的实体时，禁止自造 ID 配自造名称。必须：① 按**业务键**（PLM `SkuCode`、平台单号等）引用，而非凭空造 ID；② 在**单一契约表**集中声明引用（WMS 为 `Persistence/DemoPlmCatalog.cs`），演示种子和测试一律从契约取值，不得散落硬编码；③ 引用的 ID 必须在源系统主数据中**真实存在**，且名称/SKU/申报要素与主数据一致；④ 加**跨系统一致性测试**校验契约与源库匹配（如 `CrossSystemMasterDataTests`）。违反表现：`PlmProductId = 4` 配"智能手表"——PLM 里 4 实际是"纯棉圆领 T 恤"，点开产品完全对不上。

9. **端到端链路必须用共享契约、按同一业务键串联**：禁止"每个模块各建几条互不相关的孤立样本"。PLM→OMS→WMS→FIN 的演示数据必须在**单一共享契约** `OctopusCommon/Seeding/DemoScenarioCatalog.cs`（OMS/WMS/FIN 三项目共同引用）中声明链路，统一业务键 = 平台订单号 `ChainKey`，各系统单号/凭证号由契约派生：基础链路 `OutboundCode` / `LabelNo` / `TrackingNo` / `ClearanceNo` / `CustomsDocNo` / `OmsOrderNo` / `AfterSaleNo` / FIN `SourceRef`，B5 功能 `RmaNo` / `QcNo` / `BillNo` / `SuggestionNo` / `LabelOrderNo` / `HeadwayNo` / `InboundNo` / `AuditTraceId`（均为 `xxx-{ChainKey}`）。禁止在三处硬编码同一订单号漂移。FIN 凭证号用 `CBV-` 前缀（不用 `SIM-`，那是 `FinDbSeeder` 的跳过 marker）。违反表现：双金额台账引用不存在的出库单号（`OUT-DEMO-CB04`）、面单挂 iPhone 出库单但轨迹是连衣裙、FIN 凭证与任何订单无关。

10. **订单与库存状态必须多样化**：演示数据要能触发不同业务分支，而非全是"已完成/可用"单一态。订单至少覆盖 `completed / refunded / shipped / paid / risk_hold / presale / cancelled`（见 `DemoScenarioCatalog.ExtraOrderStates`）；库存至少覆盖 `duty_paid / bonded / inspect / defect / return` 五种 `StockType`，并体现锁定量与安全库存告警。链路要同时覆盖**成功闭环、异常扣关退款闭环、在途未过账**三类，异常链路必须有告警/异常单，在途链路 FIN 侧必须留空（draft）。

11. **一单多 SKU 且金额/数量/费用自洽**：每条链路的明细由契约 `DemoScenarioCatalog.Lines(chain)` 声明（主 SKU + 搭售 SKU，全部是 PLM 真实商品），OMS 订单明细、WMS 出库明细、双金额台账、FIN 过账金额共用同一明细；`OrderAmount(chain) = Σ Qty × UnitPrice`，禁止各环节各写一套数量/金额。计费事件 `Charges(chain)` 的 `RefNo` 必须指向真实业务单号（出库/头程/库存），账单金额 = 事件之和，可逐笔追溯。货主与仓号由 `OwnerId(chain)` / `WarehouseCode(chain)` 派生，数据隔离（CB-40）与计费（CB-33）必须按链路货主落库，禁止留空。

---

## 二、WMS 栏目 ↔ 表 ↔ 演示标识映射

| 栏目 | 路由 | 数据表 | 演示标识 | 数量 |
|---|---|---|---|---|
| 仓库管理 | `/warehouse` | `wms_warehouse` | `WH-DE01` / `WH-CN-NINGBO` | 2 |
| 库存查询 | `/inventory` | `wms_inventory` | `TS-RED-M` / `DR-WHT-S`（锚定 PLM SkuCode） | 2 |
| 入库管理 | `/inbound` | `wms_inbound_order` | `IN-2024-0001` 等 | 3 |
| 出库管理 | `/outbound` | `wms_outbound_order` | `OUT-2024-0001` 等 | 2 |
| 盘点管理 | `/stocktake` | `wms_stocktake` | `ST-2024-0001` 等 | 2 |
| 商品跨境档案 | `/customs-products` | `wms_customs_product` | PLM `4`（纯棉圆领 T 恤）/ `5`（法式碎花连衣裙） | 2 |
| 平台 SKU 映射 | `/sku-mappings` | `wms_sku_mapping` | `ASIN-TS-RED-M` / `SHOPIFY-DR-WHT-S`（锚定 PLM SkuCode） | 2 |
| 头程运输单 | `/headway` | `wms_headway_shipment` | `HW-DEMO-0003` | 1 |
| ASN 预约到货 | `/asn` | `wms_asn` | `ASN-DEMO-0003` / `ASN-DEMO-0004` | 2 |
| ASN 差异收货 | `/asn`（差异区） | `wms_receiving_diff` | 短装 2 件（待确认） | 1 |
| 库存流水账 | `/stock-ledger` | `wms_bonded_ledger` | `*-DEMO-*` 单号 | 5 |
| 跨境库存总览 | `/cross-border-stock` | 聚合视图 | 由库存 + 在途头程派生 | — |
| 国际面单 | `/shipping-labels` | `wms_shipping_label` | `LBL-DEMO-0001` / `SIM-DEMO-TRACK-0001` | 1 |
| 物流轨迹 | `/tracking`（面单详情） | `wms_tracking_event` | `SIM-DEMO-TRACK-0001` | 3 |
| 轨迹异常告警 | `/tracking/alerts` | `wms_tracking_alert` | `SIM-DEMO-TRACK-0001` 的 `delay` | 1 |
| 多币种汇率 | `/currency/rates` | `wms_exchange_rate` | CNY→USD / CNY→EUR（2026-01-01） | 2 |
| 双金额台账 | `/currency/amounts` | `wms_currency_amount` | `OUT-DEMO-CB04` | 1 |
| 装箱单 | `/packing/lists` | `wms_packing_list` / `wms_packing_item` | `PL-DEMO-0001`（`BOX-DEMO-01/02`） | 1 / 2 |
| 提单 | `/packing/bills` | `wms_bill_of_lading` | `MBL-DEMO-0001` | 1 |
| 序列号追溯 | `/serials` | `wms_serial_number` | `SN-DEMO-0001` / `0002` | 2 |
| 贴标换标作业 | `/serials/orders` | `wms_labeling_order` | `LB-DEMO-0001` | 1 |
| 报关报检单据 | `/customs-documents` | `wms_customs_document` | `DEC-DEMO-0001` / `INV-DEMO-0001` | 2 |
| 关税税率表 | `/tax/rates` | `wms_tax_rate` | DE 12%/19%、US 16%/7%（2026-01-01） | 4 |
| 禁限运规则 | `/compliance/rules` | `wms_compliance_rule` | `BATTERY-ALL` / `LIQUID-DE` / `BRAND-DEMO` | 3 |
| 清关单 | `/customs-clearance` | `wms_customs_clearance` | `CLR-DEMO-0001`（detained） | 1 |
| 清关异常单 | `/customs-clearance/exceptions` | `wms_clearance_exception` | `CLR-DEMO-0001` 的 `detained` | 1 |
| 跨境看板 | `/dashboard/cross-border-dashboard` | 聚合视图 | 由链路出库/库存/库龄/轨迹聚合 | — |
| 单据文档中心 | `/documents` | `wms_document` | `DOC-{ChainKey}`（报关单/面单/提单/质检报告归档） | 7 |
| 审计中心 | `/audit` | `wms_audit_event` / `wms_domain_event` | `trace-{ChainKey}`（脱敏落库） | ≥3 |
| 仓储计费 | `/billing` | `wms_billing_rule` / `wms_billing_bill` / `wms_billing_bill_item` / `wms_charge_event` | `BILL-{ChainKey}`（事件金额=账单金额） | 3 |
| 数据隔离 | `/permissions` | `wms_user_scope` | 链路 A/C 货主 1、链路 B 货主 2 | 2 |
| 退货质检 | `/qc` | `wms_qc_order` / `wms_qc_order_item` | `QC-{ChainKey}`（四级 grade → 库存态） | 3 |
| 出库拦截 | `/outbound-intercept` | `wms_outbound_intercept` | `OUT-DEMO-HOLD-0001`（挂链路 A 货主/单号） | 1 |
| 补货建议 | `/replenishment` | `wms_replenishment_suggestion` | `RPL-{ChainKey}`（按真实库存/在途计算） | 3 |
| 库存共享 | `/inventory-share` | `oms_inventory_stock` / WMS 推送 | 按 PLM SKU 展开覆盖多渠道，可售扣在途 | 3 |
| 退货授权 RMA | `/rma` | `wms_rma` | `RMA-{ChainKey}` / 入库 `IN-RMA-{ChainKey}` | 2 |
| 售后联动 | `/rma`（同步区） | `wms_after_sale_sync` | 按 `AfterSaleNo` 幂等、HMAC 推送 | 2 |

> 演示数据统一使用独立编号段：`*-DEMO-*` 与 `CB-*` / `xxx-{ChainKey}`；PLM 商品引用**真实主数据** `4`（纯棉圆领 T 恤 / `TS-RED-M`）、`5`（法式碎花连衣裙 / `DR-WHT-S`），集中声明于 `DemoPlmCatalog`（PLM `3` 刻意不建档，用于 `/validate` 缺档案拦截演示）；独立仓号 `WH-DE01` / `WH-CN-NINGBO` / `WH-US-LAX`。**主键不固定**，由数据库自增生成。

### 端到端链路（`DemoScenarioCatalog`，编号段 `CB-*`）

| 链路 | 业务键 ChainKey | 多商品明细（契约 `Lines`） | 商品金额 | 状态闭环 | FIN |
|---|---|---|---|---|---|
| A 完结 | `CB-AMZ-DE-2601` | `TS-RED-M`×2 + `DR-WHT-S`×1 | ¥477.00 | 订单 completed → 出库 shipped（多明细）→ 面单 delivered → 清关 released → 轨迹 5 态齐全；头程/贴标/计费事件/账单/RMA/质检/审计/文档全部挂同一链 | 收入确认 + 关税计提，凭证 `CBV-AMZ-DE-2601` |
| B 异常 | `CB-SHP-EU-2602` | `DR-WHT-S`×1 + `TS-RED-M`×1 | ¥388.00 | 订单 refunded → 面单 exception → 轨迹 customs_hold → 清关 detained + 异常单 → 售后退款 + WMS 回写；第三方货主 2 | 红冲凭证 `CBV-SHP-EU-2602-R`，售后单登记该号 |
| C 在途 | `CB-TT-US-2603` | `TS-RED-M`×1 | ¥89.00 | 订单 shipped → 面单 in_transit → 清关 declared，未妥投 | 双金额台账 draft、无凭证 |

> 商品金额 = `OrderAmount(chain) = Σ Qty×UnitPrice`，与 FIN 过账金额 `AmountCny`（含税费、链路 A 1369.23 / B 2300.00 / C 0）分开保管，测试按各自口径断言，禁止混用。
> B5 功能单号全部由 ChainKey 派生：`OUT-*` / `LBL-*` / `TRK-*` / `CLR-*` / `DEC-*` / `OMS-*` / `AS-*` / `RMA-*` / `QC-*` / `BILL-*` / `RPL-*` / `LB-*` / `HW-*` / `IN-RMA-*` / `trace-*`；货主 `OwnerId(chain)`、仓号 `WarehouseCode(chain)` 同源，杜绝数据隔离与计费货主为空。
> 库存状态矩阵：`WH-DE01`(TS-RED-M duty_paid/inspect/return、DR-WHT-S duty_paid 低库存)、`WH-CN-NINGBO`(DR-WHT-S bonded/defect)、`WH-US-LAX`(TS-RED-M duty_paid 高锁定)。**不触碰**仓 4（在途 800/可售 0 断言）与 PLM 1/2（汇总 700/600 断言）。
> 跨系统串联校验：`WMS/EndToEndScenarioTests`（履约链完整 + 库存矩阵 + 幂等）、`WMS/CrossModuleComplexityTests`（多 SKU 出库 + 头程/贴标/计费/账单/RMA/质检/审计/文档同源）、`OMS/EndToEndScenarioTests`（订单锚定 PLM SKU + 售后串联 FIN + 状态多样化）。
> 存量库升级：`WmsDbSeeder.MigrateChainEnrichment` 为旧演示明细补 `PlatformOrderNo/OwnerId`、把"演示规格"就地迁移为真实 SKU 并删重复行；`OmsDbSeeder` 幂等补齐金额与多商品明细；质检旧别名 `QC-DEMO-*` 迁移为 `QC-{ChainKey}`。

---

## 三、实现方式（必须遵守）

```text
Seed(db):
  EnsureSchema(db)                    // ADR-007 列级自愈，早于一切早退
  if (!db.<基准表>.Any()) SeedBaseline(db)   // 基准种子只在新库执行一次
  SeedCrossBorderDemo(db)             // 按业务键幂等补种，分阶段 SaveChanges
  db.SaveChanges()
```

`SeedCrossBorderDemo` 必须分三阶段落库（每阶段后主键已生成，才能安全建立下一层关联）：

```text
阶段 1：补仓库 → SaveChanges() → 得到真实 WarehouseId
阶段 2：补库存 / 海关档案 / SKU 映射 / 头程 / ASN（引用真实 WarehouseId、ShipmentId）→ SaveChanges() → 得到真实 InventoryId / AsnId / AsnItemId
阶段 3：补差异单 / 流水账（引用真实 InventoryId / AsnItemId）→ SaveChanges()
```

B5 与复杂链路数据在基准种子之后按契约补种：`SeedLinkedScenarioDemo`（多商品出库/头程/贴标/计费事件/账单）→ `SeedQcDemo` / `SeedRmaDemo` / `SeedReplenishmentDemo` / `SeedAuditDemo` / `SeedDocumentDemo`（均用 ChainKey 派生单号）→ OMS `SeedLinkedOrders` / `SeedInventoryShare`。存量库先执行 `MigrateChainEnrichment` 就地迁移旧演示数据，再补种；所有方法按业务键判重，重复执行无副作用。

- **禁止**把演示数据写进 `SeedBaseline` 里用 `if (!db.X.Any())` 整表判断的块——演示数据先插入会"占位"，导致基准种子被跳过（曾导致 9 项测试失败）。
- **禁止**硬编码主键做跨单据关联（旧规则"显式固定 ID"已被废弃：曾在真实存量库撞 `wms_inventory.InventoryId`，服务启动崩溃、全部演示数据回滚）。改为分阶段保存后查询真实生成 ID。
- **禁止**演示数据触碰测试精确断言依赖的值：PLM `1/2` 跨仓库存汇总 `700/600`、仓 `4` 在途 `800`、跨境总览按仓库去重、仓 `5` 两类库存数量。
- **必须**为存量库的旧演示数据写就地迁移：若业务键变更（如自造 SKU → 真实 PLM SkuCode），在 `SeedCrossBorderDemo` **之前**按旧键定位并更新字段，**保留主键**避免流水账/ASN 关联断裂，且重复执行无操作；否则新旧数据会并存。

---

## 四、新增栏目的落地步骤

1. 在 `WmsDbContext` 注册 `DbSet`，在 `WmsDbSeeder.EnsureSchema` 补建表 SQL（存量库）。
2. **若引用其他系统主数据**：先在契约表（`DemoPlmCatalog`）按业务键声明引用，核对源系统真实 ID/名称/SKU，种子与测试一律从契约取值。
3. 在 `SeedCrossBorderDemo` 中按唯一业务键补一条演示记录，使用 `*-DEMO-*` 编号段。
4. 若栏目依赖其他演示单据，一并补齐全链路数据（自包含）。
5. 在 `SeedDataTests.ListEndpoints` 加入该栏目的列表 API，验证返回非空。
6. 更新本规则第二节映射表。
7. 运行 WMS 全量测试 + 前端构建，确认既不破坏既有断言、栏目也有数据。

---

## 五、验收

- `SeedDataTests.EveryListView_HasDemoRows`：每个栏目列表 API 返回非空（含 B5 新增栏目）。
- `SeedDataTests.Seed_Again_IsIdempotent_ForDemoData`：重复执行 Seed 后各演示表计数不变。
- `SeedDataTests.Seed_OnExistingDb_StillAddsDemoData`：模拟存量库（已有基准数据、无演示数据）执行 Seed 后演示数据补齐，且基准种子不重复执行。
- `CrossSystemMasterDataTests`：契约声明的 PLM ID/名称/SKU 与源库真实主数据一致；已落库的演示库存/档案只引用契约产品；未声明 ID 被拒绝。
- `CrossModuleComplexityTests`：三条链路的多 SKU 明细金额/数量自洽，出库多明细、头程/贴标/计费事件/账单/RMA/质检/审计/文档均按 ChainKey 串联；幂等重跑不重复。
- 真实库（data/*.db）自愈验证：直接调 Seed 后 `outbounds=3`、`multiSkuOutbounds=2`、`headways=3`、`labels=3`、`bills=3`、`chargeEvents>0`，四库按 ChainKey 可串联；验证后删除临时项目。
- 全量测试与前端构建通过，8 个历史坏 `package-lock.json` 不进入变更。
