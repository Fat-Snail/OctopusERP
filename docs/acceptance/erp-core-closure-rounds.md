# ERP 核心闭环完善与验收记录

> 更新：2026-12-19。代码仍在工作区，未提交 Git。本文只记录**已经由测试验证**的行为；设计完成但未覆盖的部分不计入通过。

## 第 1 轮：先修真实断链

| 范围 | 已实现行为 | 验收测试 |
|---|---|---|
| OMS → WMS | 支付订单下推时同步创建 WMS 待出库单；按 OMS 订单 ID 幂等；WMS 失败时订单保持 `paid`；成功后回填出库单 ID | `OmsOutboundWebhookTests`、`OmsPushFailureTests` |
| WMS → OMS | 发货后真实调用 OMS 回调；失败进持久发件箱，退避重试，10 次转 `dead` | `OmsShipCallbackTests` |
| 采购 → 收货 | OA 审批传递完整采购行到 WMS 待收货单；支持部分收货；收齐才完成 | `PurchaseInboundWebhookTests` |
| 收货 → FIN | 已收齐的采购入库产生 FIN 应付事件；WMS 回调使用持久发件箱 | `PurchaseInboundWebhookTests` |
| WMS → FIN | FIN 新增内部凭证确认接口；凭证不存在/未过账/金额不一致时 WMS 不得标记 posted；修复 WMS/FIN 默认密钥不一致 | `InternalVoucherConfirmationTests`、`CurrencyPostingFailureTests` |
| CRM 审批 | 合同、回款、报价不再生成伪审批 ID；合同/回款模板 54/55；审批提交失败不推进状态；大额回款（≥10 万）必须审批 | `ApprovalOaIntegrationTests` 及既有合同/回款/报价测试 |

## 第 2 轮：验收基线与 MRP 首版

### 真实跨服务 O2C 闭环

`RealOmsWmsFlowTests` 在同一测试进程内启动两套独立 API 与两份独立 SQLite：

1. OMS 创建订单并支付；
2. OMS 通过真实 HTTP 下推到 WMS；
3. WMS 创建待出库单；
4. WMS 发货并扣减库存；
5. WMS 通过签名回调把出库单号回写 OMS；
6. 断言 OMS 订单为 `shipped`、WMS 出库单为 `shipped`，两边出库单 ID 一致。

测试没有直接调用接收端 Action，也没有给 OMS 下推或 WMS 回写使用静态响应桩。

### MRP 首版

接口：

- `POST /api/mrp/runs`
- `GET /api/mrp/runs`
- `GET /api/mrp/runs/{id}`
- `POST /api/mrp/runs/{id}/release`
- `GET /api/mrp/runs/{id}/release`

首版口径：

- 需求：OMS 状态为 `paid` / `processing` 的订单行；
- 产品映射：`PlmProductId → MES 同步记录`，回退 `ProductCode/SKU`、产品名；
- 成品供应：WMS 可用库存（扣锁定、仅可用、剔除保税）+ 未完工生产订单（`planned/released/in_progress` 的计划未完工量）；
- 净生产需求 = max(0, 销售需求 - 可用成品库存 - 未完工在制)；离散数量向上取整；
- BOM 展开按 `数量 × (1 + LossRate) × 净生产数量`，共享物料先汇总；
- 采购缺口 = max(0, 汇总物料需求 - 物料可用库存)；
- 每次运行保存 `mes_mrp_run` 快照，含建议与警告。
- 释放：`make` 建议生成 `draft` 生产订单，`buy` 建议合并生成一张 `draft` 采购申请；`mes_mrp_release.RunId` 唯一，重复释放返回同一结果，不重复生单。
- 采购申请可 `submit → approve → convert-to-po`，转单时按明细录入采购单价，生成一张草稿采购单并维护 PR→PO 双向可追溯；未审批申请不能转单，重复转换返回同一张 PO。

已验证：在制 500 覆盖 500 需求时不重复建议；需求 2000 时按在制 500 得到净生产 1500，并正确扣除物料库存；未匹配 SKU 进入 warnings 且不导致崩溃。

**当前边界**：这是订单驱动的单层 BOM MRP 首版，尚未实现采购在途预计供应、多级 BOM、提前期倒排、ATP/CTP 承诺；建议可释放为草稿生产订单/采购申请，但草稿生产订单若产品无可用工艺路线仍不能直接排程，采购申请的审批目前仅本地状态机、尚未接 OA，采购单审批通过后的入库/应付链已由第 1 轮覆盖。不得把本记录当作这些能力的验收证明。

## 本轮回归结果

| 子系统 | 通过数 |
|---|---:|
| WMS | 517 |
| MES | 186 |
| OA | 160 |
| OMS | 127 |
| CRM | 122 |
| FIN | 115 |
| **合计** | **1227** |

已执行：

```bash
dotnet test OctopusWMS/tests/OctopusWMS.Api.Tests/OctopusWMS.Api.Tests.csproj --no-restore
dotnet test OctopusMES/tests/OctopusMES.Api.Tests/OctopusMES.Api.Tests.csproj --no-restore
dotnet test OctopusOA/tests/OctopusOA.Api.Tests/OctopusOA.Api.Tests.csproj --no-restore
dotnet test OctopusOMS/tests/OctopusOMS.Api.Tests/OctopusOMS.Api.Tests.csproj --no-restore
dotnet test OctopusCRM/tests/OctopusCRM.Api.Tests/OctopusCRM.Api.Tests.csproj --no-restore
dotnet test OctopusFIN/tests/OctopusFIN.Api.Tests/OctopusFIN.Api.Tests.csproj --no-restore
```

WMS 前端 `npx vue-tsc --noEmit` 通过。

## 第 3–4 轮：采购申请转单与三单匹配

### 采购申请 → 采购单

- 采购申请支持 `submit → approve → convert-to-po`；未审批不能转单；可按行录入采购单价。
- 转换生成草稿采购单并写回 `ConvertedPurchaseOrderId`；重复转换返回同一张 PO。

### 三单匹配

- WMS 采购收货保存采购行 ID 与采购单价；完整收货向 FIN 发送逐行 `orderedQty / receivedQty / unitPrice / mesPurchaseItemId`。
- FIN 新增 `fin_goods_receipt` 和 `fin_supplier_invoice` 等表及接口：
  - `GET /api/ap/goods-receipts`
  - `GET /api/ap/supplier-invoices`
  - `POST /api/ap/supplier-invoices`
- WMS 新版带明细的收货事件只登记收货快照，**不提前生成 AP**；每次部分收货都会更新累计快照（乱序旧事件不会把累计实收改小）；不带明细的历史事件保留旧的暂估应付兼容路径。
- 供应商发票提交时逐行比较：采购订单数量、WMS 实收数量、采购单价。只允许发票数量 ≤ 实收 ≤ 订购、发票单价与采购单价一致且采购行存在时通过。
- 匹配通过才生成正式 `FinApInvoice` 与凭证（借 1405、贷 2202）；存在差异则落 `exception` 和 `matchResultJson`，不生成 AP。
- 供应商发票号幂等；重复提交不会重复生成 AP。
- 分批收货后可通过 `POST /api/ap/supplier-invoices/{id}/rematch` 重新匹配异常发票；已匹配/已生成 AP 的发票重复调用幂等。
- 差异发票可通过 `POST /api/ap/supplier-invoices/{id}/approve-exception` 做例外审批；必须填写理由，保留原差异 JSON，并记录审批人/时间。

**当前边界**：尚无供应商发票行更正入口与发票作废/红字；付款只能针对已生成的 AP 发票，但历史/种子 AP 与供应商发票无关联；收货明细由 WMS 推送的采购订单快照而来，匹配时未回读 MES 实时采购单。

## 第 5–6 轮：来料质检门禁

- 采购来料收货先进入 `inspect` 待检库存，不再直接进入可售库存；每次部分收货按本次数量生成 `IQC-*` 质检单。
- `PUT /api/qc-orders/{id}/incoming-result` 录入合格/不合格数量；两者之和必须等于送检数量。
- 合格数量从待检转采购原库存属性（如完税可售），不合格数量转不良品；全部操作经库存台账留痕。
- 支持 `passed / partially_passed / rejected`，记录 `AcceptedQty / RejectedQty / note`，重复处置被拒绝。
- 退货质检仍走原 `grade / relist` 路径，来料质检与退货质检由 `sourceType` 隔离。

**当前边界**：尚无 MES 过程/成品检验、NCR/CAPA、供应商质量评分、复检/让步接收、召回追溯和质检超期任务；来料质检结果目前也未阻断三单匹配/付款。

## 第 7 轮：移动加权库存成本与 COGS

- `WmsInventory.AverageCost` 保存移动加权平均单位成本；库存台账新增 `UnitCost / Amount`。
- 采购入库按采购单价滚动平均成本；来料质检合格/拒收数量转库时继承原平均成本。
- 库内移库、跨仓调拨、清关放行（保税转完税）均继承源库存平均成本；调拨按源分配行加权后作为在途成本传递。顺带修复新库位移库会预置数量后重复增加、导致目标库存翻倍的问题。
- 销售出库按当前平均成本累计 COGS；成本大于 0 时通过 WMS 发件箱向 FIN 发送 `/api/webhook/wms-cogs`。
- FIN 接收后按出库单幂等创建并过账凭证：借 `6401 主营业务成本` / 贷 `1405 库存商品`，可按出库单追溯。
- 采购价 100×10 与 120×10 后平均成本为 110；出库 5 的流水成本为 -550，已由测试验证。

**当前边界**：采购入库、来料质检转库、销售出库、移库、调拨、清关转库和退货质检转库已接实际成本；生产入库、领料与 WIP、人工/制费分摊、成本差异和期末成本调整仍待补。平均成本目前是仓库库存行级别，尚未按批次/货主做独立成本层。

## 第 8–9 轮：客户信用控制

- `crm_customer` 新增 `CreditLimit`（null = 未授信、不做额度限制）和 `CreditStatus`（active / hold）。
- `GET /api/customer/{id}/credit` 返回额度、已占用、可用额度和未结合同数。
- `PUT /api/customer/{id}/credit` 设置/冻结/恢复授信，必须填写原因并写客户审计日志；普通销售无权限，仅拥有 `crm:credit:manage` 的授信管理员可操作。
- 已占用 = 非草稿/非取消/非终止合同的 `max(0, 合同金额 - 已确认回款)` 汇总；确认回款立即释放额度。
- 合同提交 OA 前检查信用；OA 审批通过、激活前再次复核；若冻结或额度不足则退回草稿，不激活、不触发库存预占。

**当前边界**：信用仅作用于 CRM 合同，尚未覆盖 OMS 电商客户、报价占用、授信临期/自动冻结、逾期自动停授、超额审批/临时授信和信用保险；客户列表页也尚未展示信用余额。

## 第 10 轮：OMS 退款完成 → FIN 自动入账

- OMS 的退款/退货售后完成时，若未人工填写凭证号，自动调用 FIN `POST /api/webhook/oms/refund-completed`。
- FIN 按售后单号幂等生成并过账凭证：借 `6001 主营业务收入`（红冲）/ 贷 `1002 银行存款`；新增 `fin_sales_refund` 记录关联售后单与凭证。
- OMS 回写 FIN 返回的 `voucherNo` 到售后单 `FinanceVoucherNo`。
- 财务调用失败不回滚已完成的实物售后；新增 `POST /api/after-sale/{id}/sync-finance` 补偿入口，凭证号已存在时幂等返回。

**第 10 轮完成时边界**：当前退款凭证直接冲减收入并贷记银行，尚未与原应收发票逐单核销（第 25 轮已补手工贷项通知单/红字 AR）；退货成本回冲在 WMS RMA 收到实物时触发（见下），部分多次退款上限累计校验和失败自动重试队列仍缺。

## 第 11 轮：固定资产与折旧

- 新增固定资产卡片：资产编号、原值、净残值率、使用年限（月）、购置日期、累计折旧、净值、状态。
- 新增接口：`GET/POST /api/fixed-assets`、`GET /api/fixed-assets/{id}/depreciations`、`POST /api/fixed-assets/depreciate/{periodId}`。
- 直线法月折旧：购置次月起计提；月折旧 = 原值 ×(1−残值率)/使用月数；末期累计不超过应计折旧额。
- 同资产+同期间折旧明细唯一；同期重复计提返回原结果，不重复生成凭证。
- 自动生成并过账折旧凭证：借 `6602 管理费用` / 贷 `1602 累计折旧`；1602 对旧库自动补齐，并在资产负债表中作为资产备抵（负数）列示。

**当前边界**：尚无资产变更/调拨、减值、在建工程转固、多折旧方法、分类年限自动判断、税务折旧差异和资产盘点；资产入账时不会自动生成购置付款凭证。（资产出售/报废处置已在第 23 轮补齐）

### 第 11 轮补充：退货入库成本回冲

- WMS RMA 退货入库时，从原销售出库台账按商品恢复加权单位成本，并作为 `return` 库存的平均成本；无原出库成本时才按 0 处理。
- 退货数量 × 恢复成本通过 WMS 持久发件箱发 FIN `/api/webhook/wms-return-cogs`。
- FIN 按 RMA 单号幂等生成并过账凭证：借 `1405 库存商品` / 贷 `6401 主营业务成本`。
- 同时修复 RMA 收货与部分收货语义不一致（创建时预置数量又累加，导致收货校验失败）的问题。

**当前边界**：仅在存在原出库成本台账且 RMA 已实际收货时回冲；多次部分退货、原出库历史成本缺失、退货费用/关税处理和销售退款凭证与成本回冲的跨系统统一对账仍未完成。

## 第 12–13 轮：预算编制与执行

- 新增按期间+科目的预算行，期间内同科目唯一；可整体替换编制结果，已关账期间禁止修改。
- `GET /api/budgets/{periodId}` 返回预算、实际、余额、使用率和是否超预算；`PUT /api/budgets/{periodId}` 保存预算。
- 实际发生额只统计该期间已过账且非结转凭证，收入/费用按科目余额方向取正向金额；避免月结损益结转把预算执行额冲成 0。
- 预算读取、维护权限分别挂到 `fin:budget:read` / `fin:budget:manage`，会计和记账员可维护，总裁只读。

**当前边界**：预算目前仅按期间和科目，不含部门/项目/利润中心维度；尚无预算编制审批、版本/调整、滚动预测、费用申请占用和预算预警。

## 第 17 轮：预算控制

- 凭证过账前检查该期间有预算的费用科目：若 `已发生 + 本次费用净额` 超过预算额，则拒绝过账并返回科目、预算、已发生和本次金额。
- 月结损益结转凭证（`voucherType=closing`）不受预算控制影响，避免结转被超支误拦。
- 调高预算后可对原草稿重新调用过账，不需要重新录入；被拦截的草稿不计入实际发生额。
- 预算调低至低于已发生额时，执行分析可正确显示负余额、使用率和超预算状态。

**当前边界**：预算控制目前覆盖所有带预算的费用科目凭证；尚无超预算审批/例外放行、部门或项目责任中心预算、预算冻结、预算预警和承诺占用。

## 第 18 轮：OA 采购审批可靠投递

- 采购审批通过后的 WMS 待收货单预约、MES 审批回调不再 fire-and-forget：先写入 `oa_outbox_message`，由后台任务按退避策略投递。
- 投递只有 HTTP 成功且业务 `code=200` 才算完成；失败保留 `pending` 和错误原因，10 次后进入 `dead`。
- 审批产生业务状态与发件箱记录同库提交；WMS/MES 短暂不可用不会导致审批通过后永久丢失入库预约或状态回写。
- OA 测试关闭后台轮询，采购契约测试显式触发投递；另有失败→重试→成功测试验证投递次数与状态。

**第 18 轮完成时边界**：仅把采购审批的 WMS/MES 关键回调接入发件箱；报价、合同、报销通知、普通审批结果等 OA 其他出站事件仍部分使用 fire-and-forget，需要逐步统一。（第 19 轮已统一业务事件，通知类仍即时发送）

## 第 14 轮：AP 付款凭证

- AP 付款登记现在先生成并过账付款凭证：借 `2202 应付账款` / 贷 `1002 银行存款`，再登记付款并更新发票已付金额/状态。
- 凭证 Source=`mes-ap-payment`，SourceRef=付款单号；发票部分付款为 `partial`，付清为 `closed`。
- 超额付款被拒绝，不生成付款也不生成凭证；凭证创建或过账失败时不登记付款。

**当前边界**：付款仍为即时付款登记，未实现付款申请、批次、审批、银行代发和付款撤销/红冲。

## 第 15 轮：供应口径 ATP

- 新增 `GET /api/mrp/atp?skuCode=&quantity=&requiredDate=`。
- `可用量当前` = max(0, 可用库存 − OMS 已付款/处理中需求)；已付款需求把库存占用，不重复承诺。
- `交期前可承诺量` = max(0, 可用库存 + 交期前已确认未完工生产订单 − 已付款需求)；只统计 `planned/released/in_progress` 且计划完工日不晚于需求日的生产订单。
- 返回可立即承诺、可按交期承诺、交期前缺口；缺料时返回具体差额。
- 该能力是供应口径 ATP，不含工作中心有限产能、换线、节假日日历和原料约束的详细 CTP 运算。

**当前边界**：未把 ATP 回写到 CRM/OMS 报价或下单接口；未按客户、订单优先级分配承诺量，也未结合采购在途和有限产能。

## 第 16 轮：现金预测

- 新增 `GET /api/cash-forecast?asOf=&days=`，默认未来 30 天，支持 1–365 天。
- 期初现金 = 截至 `asOf` 日初已过账凭证在 `1001 库存现金` + `1002 银行存款` 科目的净余额。
- 预测流入 = 未结应收的发票余额（按到期日分日；逾期应收计入首日）；预测流出同理取未结应付。
- 返回逐日 opening / inflow / outflow / net / closing，及区间总流入、总流出、期末现金、最低现金和最低点日期。
- 无银行凭证配置时资金预测仍可基于总账运行，不依赖外部银行适配器。

**当前边界**：预测只包含到期的应收应付，不含合同约定分期、员工薪酬、税费、资本开支、采购在途现金付款、融资与汇率因素，也没有滚动预测情景和最低现金安全线预警；银行余额仍以总账为准，未与真实银行流水强制对账。

## 第 19 轮：OA 业务事件统一走持久发件箱

- 普通审批通过/驳回后的 CRM、MES 业务回调也改为写入 `oa_outbox_message`，不再 fire-and-forget。
- 报销审批通过后的 FIN 费用凭证事件同样进入持久发件箱，避免 OA 发完即丢、FIN 未收到时无法重送。
- 重新查询 OA 代码，已无 `PostToCrm/Mes/Wms/Fin` 业务事件直接 fire-and-forget 调用；仅保留用户铃铛/UMC 通知等非关键即时提示。
- 新增真实审批接口测试：终审通过后 CRM `/api/approval-callback` 与 MES `/api/webhook/approval-callback` 两条载荷已写入发件箱并待投递。

**当前边界**：SLA 提醒、审批结果铃铛等非关键通知仍是即时推送，不具备持久重试；发件箱后台任务仍按固定 5 秒轮询，尚无人工“立即重发”接口和死信处理页面。

## 第 20 轮：CRM 合同激活发件箱

- 新增 `crm_outbox_message` 持久发件箱（含旧库自愈建表）和后台重试任务。
- 合同审批通过激活、以及手工执行激活，统一在同一事务中写合同状态与待发事件：
  - WMS `/api/webhook/reserve-stock`（合同数量和商品预占）；
  - 服装客户同时发 MES `/api/webhook/garment-order-created`（排程订单池）。
- 投递按 WMS/MES/FIN 目标选择地址、HMAC 密钥和签名头；仅 HTTP 成功且业务 `code=200` 才算送达，失败留待重试，10 次后转 `dead`。
- CRM 测试显式触发投递前关闭后台轮询，另有合同激活发件箱落库与失败重试验收。

**第 20 轮完成时边界**：CRM 回款同步 FIN 仍为同步确认并保留 approved 可重试状态，未迁移到发件箱；客户/合同其他通知、UMC 铃铛仍即时发送。（第 21 轮已补回款 FIN 自动重试）

## 第 21 轮：CRM 回款同步 FIN 自动重试

- 回款确认仍优先同步调用 FIN：成功立即确认；FIN 失败时回款保持 pending/approved，不提前 confirmed。
- 失败后将 `/api/webhook/crm/payment-received` 回款核销事件写入 CRM 持久发件箱，后台按退避策略自动重发。
- 同一笔回款已有 pending 事件时，重复点击确认不会重复入队。
- 发件箱投递成功（HTTP + 业务 code=200）后，自动把对应 pending/approved 回款推进为 confirmed；FIN 对回款 ID 幂等，重复投递不重复核销。
- 新增大额审批失败重试、发件箱单条入队和投递成功后回款确认的验收测试。

**当前边界**：自动重试当前仅覆盖回款同步 FIN；若 FIN 已成功但发件箱投递结果丢失，后续幂等重投即可确认。发件箱暂无人工立即重发/死信页面。

## 第 22 轮：集团合并试算与手工抵销

- 新增集团合并试算接口：`GET /api/consolidation/trial-balance/{periodId}`，跨全部组织汇总已过账凭证，并给出按组织的凭证数与借贷发生额。
- 新增独立合并层抵销分录：`GET/POST /api/consolidation/eliminations`、`DELETE /api/consolidation/eliminations/{id}`。
- 每笔抵销校验期间、科目存在、借贷非同一科目且金额 > 0；不改变各法人账簿，只在合并试算中叠加抵销借方/贷方。
- 返回账簿发生额、抵销发生额、合并后发生额、科目余额，借贷平衡与抵销金额合计；同期间可增删多笔抵销，合并执行前后均保持借贷平衡。
- 新增集团合并读取/维护权限：`fin:consolidation:read`、`fin:consolidation:manage`。

**当前边界**：目前只有手工抵销的集团试算平衡，未实现内部交易自动识别/自动抵销、内部往来对账、长期股权投资与少数股东权益、外币折算、合并资产负债表/利润表和合并工作底稿。

## 第 23 轮：固定资产处置

- 新增 `POST /api/fixed-assets/{id}/dispose`，支持出售或报废；处置款可为 0。
- 处置自动生成并过账清理凭证：借记累计折旧/银行存款、贷记固定资产原值，差额记入新增 `6115 资产处置损益`（收益贷记、损失借记）。
- 资产状态改为 `disposed`，记录 `DisposedAt`、`DisposalProceeds`、`DisposalVoucherId`，不能重复处置。
- 原值与累计折旧被转销，处置后不再参与后续折旧；`6115` 科目对旧库启动幂等补齐。
- 测试覆盖 12,000 原值、2,000 累计折旧、11,000 处置款的收益 1,000，以及报废损失 1,000 和重复处置拒绝。

**当前边界**：处置仅处理固定资产清理的简化出售/报废；尚无处置审批、资产清理中转科目、批量处置、保险赔偿、报废残值入库和所得税/增值税处理。

## 第 24 轮：WMS/OA/CRM 发件箱运维接口

- 三个系统各新增管理员接口：`GET /api/outbox?status=&limit=` 查询发件箱，`POST /api/outbox/{id}/retry` 人工立即重发。
- 重发将非 delivered 消息（含 dead）重置为 pending、失败次数清零、清除旧错误并立即尝试投递；已送达消息不允许重复发送。
- 权限：WMS 使用既有 `wms:audit:manage`（管理员），OA 新增 `oa:outbox:manage`，CRM 新增 `crm:outbox:manage`（后两者仅 admin 通配权限，未授予普通/业务编辑岗）。
- 测试在三个系统均写入 dead 消息，验证管理员可查、重试后 delivered 且 attempts=1；后台轮询关闭时也能通过接口即时恢复。

**当前边界**：目前只有 API，没有管理页面；通知类消息仍未持久化；人工重试要求目标系统恢复且配置正确，失败时消息保留 pending 并记录错误。

## 第 25 轮：应收贷项通知单与红字应收

- 新增应收贷项通知单：`GET/POST /api/ar/{invoiceId}/credit-notes`，贷项单号 `CN-*`，关联原发票和已过账凭证。
- 贷项金额不能超过未收余额（原金额 − 已收款 − 已贷项），不能对作废发票或负数金额开单；贷项后发票状态按已收+已贷重算。
- 自动生成并过账红字应收凭证：借 `6001 主营业务收入` / 贷 `1122 应收账款`。
- 原发票增加 `CreditedAmount`；收款上限、发票状态、账龄、资金预测、付款动线和 BI 未收余额全部按扣减贷项后的余额计算。
- 验收覆盖 1,000 应收开 300 贷项：应收余额 700、后续贷项上限、700 收款后结清、红冲凭证平衡，旧库 `CreditedAmount` 列自动补齐。

**当前边界**：贷项目前由 FIN 人工开具，尚未自动由 OMS 售后退款/退货单触发，也未与原收款逐笔核销并自动退款；不支持部分冲销税额或发票行级贷项。

## 第 26 轮：OMS 关联合同的退款自动贷项

- OMS 退款回调新增可选的 `crmContractId`（从订单关联的 CRM 合同取得）。
- 若 FIN 按合同找到有效应收且该发票未收余额足够，售后金额自动生成关联售后单号的贷项通知单（收入红冲/应收冲销），再生成银行退款结算凭证（借应收/贷银行）。
- 两张凭证合计与原来的直接退款（借收入/贷银行）净影响一致，但原应收被正确红冲并可追到发票。
- `FinArCreditNote.AfterSaleNo` 作为幂等键：重复回调不重复开贷项、不重复结算；重试时若贷项已生成会继续补结算和退款记录。
- 若没有关联应收、应收已作废或未收余额不足，保留直接退款分录，不阻断 OMS 售后完成。

**当前边界**：仅合同关联且未收余额足够的退款自动贷项；多笔部分售后累计上限仍以每笔 OMS 金额校验为主，尚未做跨售后累计与发票行级红冲；贷项与收款逐笔核销、贷项后自动退款也仍待补。

## 第 27 轮：CRM→WMS 真实双服务验收与预占幂等

- 新增真实 CRM→WMS 端到端测试：CRM 与 WMS 是两份独立 `Program`、两个独立内存库，合同执行激活 → CRM 发件箱 → 真实 HTTP 管道与 HMAC → WMS `reserve-stock` → 查询 WMS 库存锁定量。
- 发件箱消息变为 `delivered`，WMS 真实库存锁定量增加合同明细数量，并留下 `wms_stock_reservation` 回执。
- 修复重试场景新增的风险：WMS `reserve-stock` 按 `CrmContractId` 幂等，同一合同重复回调只锁一次库存；旧库存预占测试仍通过。
- 新增重复预占回调测试：同一合同同一清单发送两次，锁定量仅增加一次；WMS 新表支持旧库自愈建表。

**当前边界**：真正跨多个独立 `Program` 的端到端测试现覆盖 OMS↔WMS 与 CRM→WMS 两条；P2P（OA→WMS→FIN、MES→WMS）和 QMS/退货跨服务仍主要用契约测试与真实 HTTP 单链路覆盖，尚未做到全链路多服务同时起停。

## 第 28 轮：MES 工单完工入库可靠投递与 WMS 幂等

- MES 工单完工的 WMS 生产入库事件由 fire-and-forget 改为 `mes_outbox_message` 持久发件箱（含旧库自愈建表、后台退避重试、管理员查询/人工重发服务方法）。
- 完工状态与待发入库事件同库提交；完工响应不再依赖 WMS 当下在线。
- WMS `receive-goods` 对 `MesWorkOrderId>0` 的生产入库回调按工单号幂等：重复回调返回成功但不重复建入库单、不重复增加库存。
- 新测试验证工单完工后发件箱记录为 pending、目标 WMS、载荷包含完整工单/数量；WMS 同工单回调两次只生成一张入库单和一次库存增加。

**当前边界**：MES 发件箱尚未加管理员 HTTP 控制器；MES→WMS 的全链路真实双服务测试尚未建立。采购在途供给未纳入 MRP，因为 MES 尚无采购已收数量回写，贸然纳入会重复计算。

## 第 29 轮：MES 发件箱管理员接口与最终全量回归

- MES 新增 `GET /api/outbox?status=&limit=` 与 `POST /api/outbox/{id}/retry`，管理员权限 `mes:outbox:manage`（仅 admin 通配，不授予车间编辑岗）。
- 可查询 pending/dead 发件箱消息；人工重试会重置失败计数与错误后立即投递，送达后 attempts=1。
- 测试通过写 dead 工单入库事件 → 管理员查询 → 人工重试 → delivered 的接口级流程。
- 再次运行全部六个相关子系统全量回归，无失败：WMS 525、MES 188、OA 163、OMS 128、CRM 130、FIN 131。

## 最新回归结果

| 子系统 | 通过数 |
|---|---:|
| WMS | 525 |
| MES | 202 |
| OA | 163 |
| OMS | 130 |
| CRM | 131 |
| FIN | 131 |
| **合计** | **1282** |

## 下一阶段未完成

1. 采购在途、多级 BOM、提前期、ATP/CTP 接入报价与下单、MRP 页面与采购申请 OA 审批。
2. 供应商发票行更正/作废/红冲、供应商退货、付款批次与付款申请。
3. 成本在盘点/生产/WIP/差异与期末重算的覆盖，固定资产减值/调拨，预算维度与例外审批，集团合并报表与内部交易自动抵销。
4. MES 过程/成品检验、NCR/CAPA、供应商质量、部分退货累计上限与发票行级红冲。
5. 通知类消息持久化和发件箱管理前端页面仍待补。

## 第 30 轮：最终收口审计

**结论：目标未全部完成，不标记为完成。** 已完成的缺陷闭环和阶段能力以上文逐轮记录为准，本轮只做收口核对，不再把大量测试通过等同于全量 ERP 上线就绪。

已验证证据：

- 六个相关子系统独立全量回归均通过：WMS 525、MES 188、OA 163、OMS 128、CRM 130、FIN 131，合计 1265。
- 真实双服务端到端测试：OMS↔WMS 下单、下推、发货、回写；CRM→WMS 合同激活、持久发件箱、真实 HTTP/HMAC、库存锁定量与重复回调幂等。
- 关键出站链路的持久发件箱与失败重试：WMS（出库回写/FIN 成本）、OA（采购审批/业务审批/报销）、CRM（合同激活/回款 FIN）、MES（工单完工入库），并补管理员查询、人工重试和死信恢复接口。
- 主要业务闭环：部分采购收货/三单匹配/异常审批、入库检验、移动平均成本与 COGS、退货成本回冲、客户信用、退款凭证、固定资产折旧/处置、预算与分析、现金预测、应收贷项、集团试算抵销；完整清单见上文各轮，不在此重复宣称未覆盖项。

外部凭据与未验证边界：

- FIN 银行适配器 `RealBankAdapter.IsMock` 在未配置真实银行凭证时走确定性仿真，`MockBankAdapter` 明确为沙箱；税/电子发票适配器同样不能被当作真实税局或开票平台已联调。
- OMS 平台渠道、跨境物流/支付等外部依赖没有在本轮提供新真实凭据；以上测试不能替代生产凭据下的真实回复、限额、异常码和对账验证。
- 所有上述跨系统测试在本机/内存 SQLite 和多服务 HTTP 测试宿主完成，不等同于生产中间件、消息队列、数据库隔离和灾备压测。
- 工作区改动尚未提交 Git。

仍未完成的核心范围：采购在途与多级 BOM/提前期 MRP、ATP 接入报价下单及 MRP/发件箱前端、供应商发票行级更正/作废/红冲、供应商退货、付款批次/申请、生产 WIP 与实际成本差异、固定资产减值/调拨、MES 过程及成品检验/NCR/CAPA/供应商质量、部分退货累计上限与行级红冲、预算维度与例外审批、集团合并报表/内部交易自动抵销、通知类持久化，以及多服务 P2P 全链路真实 E2E 和外部凭据实联验收。

### 补充：MES Web 增加 MRP 页面

- Aspire 面板此前没有 MRP 资源，是因为没有独立 MRP 前端项目；MRP 后端接口在 `mes-api` 的 `/api/mrp/*`。
- 已在 `OctopusMES.Web` 新增 `/mrp` 页面和“计划 → MRP 供需计划”侧栏入口，首页也加速捷入口；不是新的 Aspire 资源，Dashboard 中通过 `mes-web`（`http://localhost:5178/mrp`）访问。
- 页面支持运行 MRP、查看运行历史与建议明细、释放为草稿生产订单/采购申请、按 SKU/数量/日期查询 ATP，并在无 `mes:mrp:manage` 权限时禁用写操作。
- `npx vue-tsc --noEmit` 和 `npm run build` 通过。
- 修复现有 `/403` 路由被 Vue Router 5 拒绝（`path: '403'` 未以 `/` 开头）导致 MES 根页面整体白屏的问题；无头浏览器实测 `/login`、`/mrp` 均可渲染，控制台无运行时异常。
- 在 `MesDbSeeder.Seed` 增加幂等 `SeedMrpDemo`：写入两条演示运行 `MRP-DEMO-001`（completed，1 条生产 + 3 条采购建议）和 `MRP-DEMO-002`（partial，带未匹配 SKU 预警），引用当前 MES 产品与 BOM 物料，不依赖外部系统实时在线。MES 定向 MRP 测试与全量回归通过（189 项）。

### 补充：菜单权限与租户数据范围加固

- **菜单根因**：MES 前端原先会把本地全量菜单合并进 UMC 下发菜单；`/my-menus` 对没有 MES 页面授权的用户（李四/common）返回空且被误标记为 `local` 后，也触发了本地全量兜底。已改为：UMC 明确返回空菜单即显示空菜单；只有 UMC 真正不可达才使用本地菜单，且本地兜底每项都需要对应权限码。
- **角色授权纠偏**：`yiyi_buyer` 只保留采购工作台/供应商/采购单/询价/模具/IQC/绩效与工作台入口；`yiyi_mc` 只保留 MC 工作台/MRP/生产排程/工单相关页面；两者不再共享全部 MES 菜单。`yiyi_sales` 没有 MES 页面；`yiyi_admin` 不再显示采购/MC 岗位工作台。新增 UMC MRP 页面菜单并于种子幂等补权。
- **服务端限制**：`/api/buyer-workbench` 需要新权限 `mes:workbench:buyer`，`/api/mc-workbench` 需要 `mes:workbench:mc`；李四（销售）、普通 common 用户、采购员访问 MC、物控访问采购看板均返回 403，不能只靠隐藏菜单。
- **租户范围初版**：新增 UMC `POST /api/internal/users/scoped-user-ids` 返回数据范围用户集合；OMS 订单列表/详情/履约/写操作的 `yiyi_admin` 不再全量，改为 UMC 数据范围内的 `CreatedBy`；CRM 客户列表/详情对 `yiyi_admin` 按 UMC 部门树 `OwnerDeptId`/范围内用户过滤，公海和其他集团客户不再可见；全局 `admin` 才保留全量。
- UMC 新增 `InternalScopedUsersDto`（scope/deptIds/userIds）并测试；CRM 客户范围测试确认易尤管理员只看到 507 部门的 3 个客户，其他客户详情 404。

**仍未覆盖**：平台业务表尚未有统一 `tenant_id` 列；CRM 的合同/报价/统计、MES 其它列表和看板、FIN/WMS 多数读接口仍按“登录即可读”或全局范围返回，未完成全站租户隔离；本次先修复已复现的菜单/岗位工作台/OMS 订单/CRM 客户越权。本轮回归：6 个主相关系统 1282 项、UMC 335 项、PLM 90 项、HRM 48 项全部通过，8 个受影响前端构建通过（含 CRM/FIN/HRM/MES/OA/OMS/PLM/WMS）。

### 补充：菜单与按钮权限口径一致（OMS `oms:rule:manage` 修复）

- **复现**：OMS 的订单规则页被销售角色（`yiyi_sales`）在 UMC 菜单中看到，点进去却被路由守卫拦为“无权限，需要 `oms:rule:manage`”。
- **根因 1**：UMC 种子把整个 CRM/OMS/OA 系统所有 C 页面与 F 按钮都授予 `yiyi_sales`，其中包含 `oms:rule:manage`、`oms:risk:manage`、`oms:refund:approve` 等管理权限；采购员/MC 也仍保留越界的 MES 按钮授权。
- **根因 2**：业务系统 `SystemPermissionService` 默认 `PermissionSource=local`，只认本地角色映射，忽略 UMC 写给 access token 的 `permission` claims，导致 UMC 菜单、按钮权限与前后端 `my-perms` 口径不一致。
- **修复**：UMC 种子将 `yiyi_sales` 收窄为明确白名单的销售页面（CRM 客户/询盘/报价/合同/销售看板，OMS 订单/售后，OA 个人审批/流程/公告/考勤/会议等）及相应非管理按钮；采购员/MC 的 UMC MES 按钮权限全部移除，仅由代码岗位权限表授权；8 个业务系统 `appsettings.json` 启用 `Octopus:PermissionSource=union`，UMC 权限与本地权限取并集。
- **返回上一页**：8 个系统的 `NoPermissionView.vue` 原先把被拦截的 `from` 地址再次 `router.push()`，二次命中守卫又回到无权限页。改为优先 `router.back()`，无浏览历史时 `router.replace('/')`。
- **测试**：新增 UMC 销售角色菜单/按钮权限检查、OMS union permission claim 生效检查；本轮回归 UMC 335、OMS 130 项，前端 8 个项目全部重新构建通过。

### 补充：HRM 页面权限与读接口收紧

- **复现**：任意成员直接访问 `http://localhost:5182/home` 仍能进入 HRM，并可通过员工/薪资/假期/KPI 读接口取得数据。
- **根因 1**：HRM 4 条路由均没有 `meta.perm`，`/home` 没有任何权限码，路由守卫只检查登录状态。
- **根因 2**：HRM 的 GET 读接口只有 `[Authorize]`（员工列表/详情、薪资批次/详情、假期余额、KPI）；`HrmPermissionService` 只在写操作上生效。
- **根因 3**：HRM 前端本地兜底菜单项没有权限码；UMC 不可达时会显示全部 HRM 菜单。
- **修复**：新增 `hrm:home:view`、`hrm:employee:view`、`hrm:payroll:view`、`hrm:leave-kpi:view` 四个页面权限码；为 UMC HRM 的 4 个 C 菜单幂等写入 `Permission`，使 `yiyi_admin` 的 token claims 取得页面权限（admin 仍通配）；HRM 路由加 `meta.perm`；员工/薪资/假期/KPI 的 GET 接口全部加 `[RequirePermission]`；前端本地兜底菜单项补权限码，只允许有页面权限的管理员进入。
- **结果**：普通成员（common）、editor 直接输入 `/home`、`/employees`、`/payroll`、`/leave-kpi` 会被路由守卫送到 403，直接调用读接口也返回 403；只有拥有 UMC HRM 页面授权的 admin / yiyi_admin 可访问。
- **测试**：HRM 全量 48 项通过（新增 6 个读接口 × common/editor 拒绝测试及 UMC 页面权限 claim 放行测试）；UMC 全量 335 项通过（新增 HRM 页面权限/角色授权测试）；HRM 前端构建通过。

### Harness：新增页面/菜单的权限门禁

- 新增 `.claude/rules/permission-gate.md`：强制填写“页面权限卡”，并规定 UMC 菜单/按钮授权、前端 `meta.perm` + 本地兜底权限、后端读/写 `RequirePermission`、数据范围与租户过滤、测试与完成定义（DoD）。
- 在 `CLAUDE.md` 顶部“核心约束”和 TDD 后新增权限门禁硬规则，在 `.claude/commands/review.md` 加权限审查阻断项；`harness-template` 同步一份通用版本（规则、CLAUDE 提示、review 清单、README 索引），避免新项目复用模板时再次遗漏。
- 明确红线：只有 `[Authorize]` 的业务接口、无 `meta.perm` 的路由、UMC 空菜单回退本地全量、无 perm 的本地兜底菜单、按 systemCode 整系统批量授权、把租户管理员当全局 admin、用请求参数决定租户/数据范围、只过滤列表不做详情/统计/导出。
