# WMS 跨境能力修复清单

> **来源**：2026-12-11 对 `OctopusWMS/src/OctopusWMS.Api` 跨境模块的代码审查。
> **背景**：CB-01~CB-40 在 `CROSS_BORDER_WMS_P0.md` / `CROSS_BORDER_WMS_P1.md` 中均标记为已完成（测试全绿），本清单记录的是**实现层面的正确性与完整性缺陷**，与"功能是否交付"是两个维度。
> **审查范围**：`CrossBorder/`、`Services/{CrossBorderStock,Headway,CustomsDocument,CustomsClearance,Tax,Currency,Compliance,Outbound}Service.cs`、`Persistence/Entities.cs`、相关 Controller。
> **未覆盖**：前端页面、真实平台/物流/海关凭证接入的性能与安全细节。

---

## 严重程度说明

| 级别 | 含义 |
|---|---|
| **P0** | 会算错金额、错发货或漏拦截，直接产生资损 / 客诉 / 合规风险 |
| **P1** | 真实链路不可用，或跨模块状态不联动，导致业务闭环断裂 |
| **P2** | 设计缺口，短期可绕过，但会限制业务扩展 |

---

## P0 — 立即修复

### FIX-01 税费预估按首个商品算全单，且漏乘数量

- **位置**：`Services/TaxService.cs:96-110`（`QuoteForOutboundAsync`）
- **现状**：
  ```csharp
  var value = profiles.Sum(x => x.DeclareValue);                  // 未乘数量
  var (quote, error) = await QuoteAsync(new TaxQuoteRequest(
      order.DestinationCountry ?? "CN", profiles[0].HsCode, value, // 仅取首个 HS
  ```
- **问题**：
  1. 多商品订单只用 `profiles[0].HsCode` 匹配税率，其余商品的税则号被忽略；
  2. `WmsCustomsProduct.DeclareValue` 是**单件**申报价，累加时未乘 `RequestedQty`，买 10 件按 1 件计税。
- **影响**：预估税费系统性偏低；DDP 场景下差额由卖方承担，直接资损。
- **修复方向**：改为按出库单明细逐行计算（`DeclareValue × RequestedQty`），逐行按各自 HS Code 匹配税率后汇总 `duty` / `vat`；`TaxQuote` 需能承载多行明细（当前 record 是单 HS 结构，见 `Entities.cs:763`）。
- **注意**：`vat` 的计税基础是 `DeclareValue + duty`，逐行计算时需保持该口径。
- **验收**：一单含 2 种 HS、其中一种数量 > 1 时，预估税费等于逐行手工计算之和；现有 `TaxTests` 不回归。

---

### FIX-02 缺货时静默发货，订单仍标记 shipped

- **位置**：`Services/OutboundService.cs:134`（`ShipAsync`）
- **现状**：
  ```csharp
  if (invs.Count == 0) continue;   // 无库存直接跳过
  ...
  order.Status = "shipped";        // 仍标记已发货
  ```
- **问题**：
  1. 找不到库存时 `continue`，`ShippedQty` 保持 0，但订单仍置为 `shipped`；
  2. 库存部分满足时只扣到 0，剩余量被丢弃，无任何提示；
  3. 随后触发 CRM `ship-confirm` webhook（`OutboundService.cs:164-171`），下游认为已履约。
- **影响**：账面发货成功、实际未发货；OMS/CRM 侧状态错误，引发客诉。
- **修复方向**：`invs.Count == 0` 或 `remaining > 0` 时中止发货并返回明确错误（或按业务约定转为部分发货状态），不得静默置为 `shipped`；`ShipAsync` 目前返回 `WmsOutboundOrder?`，`null` 无法区分"不存在/状态不对/库存不足"，建议改为带错误原因的返回。
- **验收**：无库存 / 部分库存场景下，订单状态不得变为 `shipped`，且不发出 CRM webhook。

---

### FIX-03 出库链路未接入禁限运校验

- **位置**：`Services/ComplianceService.cs:53`（`ValidateAsync`）——**无任何业务调用方**
- **现状**：`ValidateAsync` 仅被 `ComplianceController.cs:30` 的独立端点调用；`OutboundService.ShipAsync`（`:117-122`）只校验 HS Code / 英文申报名 / 申报价值，**不调用禁限运规则**。
- **问题**：电池 / 液体 / 粉末 / 品牌侵权规则（`ComplianceService.cs:20`）形同虚设，禁运商品可直接发往限制目的国。
- **影响**：合规风险（侵权、禁运品出口），可能面临平台处罚或法律问题。
- **修复方向**：在 `ShipAsync`（及头程发运）前置调用 `ComplianceService.ValidateAsync`，`block` 级违规拒绝发货，`warn` 级记录告警。需同时考虑 `PackAsync` 阶段是否也应拦截。
- **验收**：带 `BatteryFlag=true` 的商品发往配置为 `block` 的目的国时，发货被拒绝且返回规则编码。

---

## P1 — 真实链路与状态联动

### FIX-04 live 模式三个 Provider 全是占位实现

- **位置**：`CrossBorder/LiveProviders.cs`（全文 26 行）
- **现状**：`LiveChannelAdapter` / `LiveShippingProvider` / `LiveCustomsProvider` 的方法体均为 `throw new NotSupportedException`。
- **问题**：`CrossBorderOptions.Mode` 默认 `simulated`（`CrossBorderContracts.cs:6`），当前所有跨境订单、面单、报关回执都是 `SimulatedProviders.cs` 用 SHA256 生成的确定性假数据。
- **影响**：**系统当前不可用于真实跨境业务**；演示与生产之间没有可切换的路径。
- **修复方向**：接入真实平台（Amazon 等）拉单 API、物流商面单 API、海关/清关行申报 API；保留 simulated 作为联调沙箱。需要凭证管理、签名、重试、限流、幂等去重。
- **备注**：这是独立且工作量最大的一项，依赖外部账号，建议单独排期。
- **排期**：专项方案见 `WMS_CROSSBORDER_FIX04_FIX08_PLAN.md`。**阶段 0 已完成**：凭证校验 / HMAC 签名 / 指数退避重试 / 幂等键 / 超时 / 结构化错误 + 真实 HTTP 调用骨架，diagnostics 暴露凭证就绪状态；fail-fast 在调用时触发（credential_missing），绝不回退 simulated。阶段 1~4 逐平台接入协议适配器（依赖真实凭证，优先 Amazon SP-API）。

---

### FIX-05 清关放行未联动库存属性（bonded → duty_paid） ✅ 已修复

- **位置**：`Services/CustomsClearanceService.cs`（`TransitionAsync`）与 `Services/StockLedgerService.cs`（`StockTypes`）
- **现状**：`StockTypes` 定义了 `bonded`（保税）/ `duty_paid`（完税）（`StockLedgerService.cs:9-15`），但全系统**没有任何 bonded → duty_paid 的转换逻辑**；清关状态改为 `released` 只更新 `Status` 字段，不触碰库存。
- **问题**：保税货清关放行后库存仍是 `bonded`，而 `ShipAsync`（`OutboundService.cs:127-132`）严格按 `StockType` 匹配消耗，**完税出库单无法消耗已放行的保税库存**。
- **影响**：清关闭环断裂；保税仓货物放行后仍不可售。
- **修复方向**：清关 `released` 时，按清关单关联的库存明细执行 `bonded → duty_paid` 转换，**必须经 `StockLedgerService.AdjustAsync` 留流水账**（`BondedLedgers`），不得直接改字段。
- **验收**：保税库存清关放行后，完税出库单可正常扣减，且 `WmsBondedLedger` 有对应记录。
- **实现**：`TransitionAsync` 流转为 `released` 时调用 `ConvertBondedToDutyPaidAsync`——按头程单明细在目的仓逐行定位 `bonded` 库存，以 `Math.Min(头程数量, 现有库存)` 为转换量（绝不透支），经 `AdjustAsync` 记一出一入两笔 `CLEARANCE` 流水，与状态变更同事务提交。无头程关联的清关单（报关单/出库单）不转换；`detained → released` 同样触发；状态机挡住重复放行，杜绝二次转换。新增 6 个测试（`BondedClearanceConversionTests`），含完税出库单消费转换后库存、异常放行、重复放行拦截。

---

### FIX-06 头程到港 / ASN 收货未校验清关状态 ✅ 已修复

- **位置**：`Services/HeadwayService.cs:9-18`（状态机）与 `Services/AsnService.cs`
- **现状**：头程状态机为 `planned → departed → in_transit → arrived → customs → closed`；ASN 收货与清关状态**无任何关联校验**（`AsnService` / `InboundService` 中检索不到 Clearance 相关引用）。
- **问题**：清关处于 `inspection` 或被 `detained` 时，货物已可收货入库。
- **影响**：扣关 / 查验中的货物提前入库，库存数据失真。
- **修复方向**：ASN 收货前校验关联头程单的清关状态，仅 `released` 允许入库；`detained` / `returned` / `destroyed`（`CustomsClearanceService.cs` 的 `ExceptionStatuses`）应拒绝。
- **实现**：`AsnService.CheckClearanceGateAsync` 在库存过账前校验——门禁只对「ASN 关联头程单且该头程单存在清关单」生效：`released` 放行；`detained/inspection/declared/returned/destroyed` 返回明确中文原因并拒绝过账；无清关关联的 ASN（保税入区/国内调拨/采购）不受影响，避免与 FIX-05 的保税入区流程冲突。无差异直过账在 `PostInventoryAsync` 前校验；差异确认路径把门禁**前置到改差异状态之前**（否则差异单变 confirmed 却无法过账、放行后也无法重试而永久卡死），被拒后差异单保持 pending，放行后可重试。登记实收与生成差异单不受拦截。新增 `AsnClearanceGateTests` 9 个用例。

---

## P2 — 设计缺口

### FIX-07 贸易术语（Incoterm）不落库，出库单硬编码 DDP ✅ 已修复

- **位置**：`Services/TaxService.cs:108`；`Persistence/Entities.cs:340-385`（出库单实体无 Incoterm 字段）
- **现状**：`TaxService` 支持 DDP / DDU 两种算法，但出库单实体**没有 Incoterm 字段**，`QuoteForOutboundAsync` 中硬编码 `"DDP"`。
- **问题**：真实业务中客户可能走 DDU（关税由买方承担），系统无法记录与区分，税费预估口径与实际不符。
- **修复方向**：出库单（及头程单）增加 `Incoterm` 字段，`QuoteForOutboundAsync` 读取实际值；需配套数据迁移（ADR-007 列级自愈）。
- **实现**：`WmsOutboundOrder` / `WmsHeadwayShipment` 增加 `Incoterm` 字段（默认 `DDP`），新增 `Incoterms` 规范化工具类（DDP/DDU 大小写归一、非法值兜底 DDP）。`QuoteForOutboundAsync` 改为读取单据落库值，DDU 只预估关税、DDP 含 VAT，快照记录实际术语；历史空值/脏数据兜底 DDP，避免误判为 DDU 漏算 VAT。创建出库单/头程单入口按 `Incoterms` 规范化，非法值回退 DDP；合单增加同贸易术语门禁（DDP/DDU 税费口径不同，禁止混装），合拆单向新单复制该字段。ADR-007 自愈列表补 `wms_outbound_order.Incoterm`、`wms_headway_shipment.Incoterm` 两列（`TEXT NOT NULL DEFAULT 'DDP'`），存量库重启自动补齐。前端头程表单增加贸易术语下拉。新增 `IncotermTests` 9 例（DDP/DDU 税费差异、读实际值、非法兜底、创建规范化、合单门禁、存量库补列）。

---

### FIX-08 退货进口（逆向跨境）无处理

- **位置**：`Services/RmaService.cs:36-38`
- **现状**：RMA 只记录了 `ReturnCountryCode`，无退税、返修报关、进口清关任何逻辑。
- **问题**：跨境退货是高频场景，当前只能当普通退货入库（`StockType = "return"`，`RmaService.cs:85`）。
- **修复方向**：补充退货进口报关单据、退税/免税处理、返修出境再入境流程。
- **排期**：专项方案见 `WMS_CROSSBORDER_FIX04_FIX08_PLAN.md`。**阶段 0 已完成**：四类退货模型（本地退货 / 仅退款 / 退运出境 / 返修再入境）+ 税务处理字段、ADR-007 自愈列、退货进口报关单据生成（draft + 幂等）、refund_only 不入库、前端同步；保守默认本地退货 + return 库存 + 不计退税，不伪造清关/退税状态。阶段 1~3 为退税规则 / 清关回执 / 前端增强（依赖业务口径与关务对接）。

---

### FIX-09 头程在途库存的 StockType 靠 ASN 反推，默认值有误 ✅ 已修复

- **位置**：`Services/CrossBorderStockService.cs:63`
- **现状**：
  ```csharp
  var type = asnTypes.TryGetValue(t.ShipmentId, out var st) ? StockTypes.Normalize(st) : StockTypes.DutyPaid;
  ```
- **问题**：头程单本身不携带库存属性，靠"关联的第一张 ASN"推断；**没有 ASN 时默认当完税（duty_paid）**。保税头程在 ASN 创建前会显示为完税在途。
- **修复方向**：头程单增加 `StockType` 字段作为权威来源，ASN 仅作校验；无法确定时不应默认为完税。
- **实现**：`WmsHeadwayShipment` 增加 `StockType` 字段（权威来源），新增 `StockTypes.NormalizeForHeadway`（空值归 `unknown`，不复用默认 duty_paid 的 `Normalize`）。`CrossBorderStockService` 删除 ASN 反推逻辑，在途按头程单自身属性归属：合法值用它，未指定/非法归 `unknown`，绝不臆断完税。创建/更新头程单规范化该字段（非法→unknown）。种子头程单显式赋值（HW-DEMO-0001=duty_paid、0002/0003=bonded、E2E 按链路扣关保税/其余完税），保持仓 4 在途 800 断言不变。ADR-007 自愈补 `wms_headway_shipment.StockType TEXT NOT NULL DEFAULT 'unknown'`。前端头程表单加"库存属性"下拉、库存总览标签补 `unknown`（待确认）。新增 `HeadwayStockTypeTests` 7 例（保税在途归属、未指定归 unknown、ASN 不覆盖头程、创建规范化、存量库补列）。

---

## 建议执行顺序

1. **FIX-01 / FIX-02 / FIX-03**（P0）——会产生资损、客诉与合规风险，优先修复；其中 FIX-01 影响每一笔跨境单金额，边界最清晰。
2. **FIX-05 / FIX-06**（P1）——清关与库存/入库的联动，修复后保税业务才真正闭环。
3. **FIX-07 / FIX-09**（P2）——字段补齐，改动小但需数据迁移；两项均已完成。
4. **FIX-04**（P1，外部依赖）——live 通道接入，依赖真实凭证，已单独立项排期，详见 `WMS_CROSSBORDER_FIX04_FIX08_PLAN.md`。
5. **FIX-08**（P2）——逆向跨境，已单独立项排期，同上方案。

> 剩余两项均采用「阶段 0 无外部依赖骨架可立即落地 + 后续阶段按凭证/业务口径到位启动」的推进方式，详见专项方案。

## 回归要求

- 每项修复需补充对应单元测试；`OctopusWMS.Api.Tests` 现有跨境相关测试包括 `CrossBorder{Stock,Outbound,E2E,Dashboard,Sandbox,Warehouse,ListContract}Tests`、`CustomsClearanceTests`、`CustomsDocumentTests`、`CustomsProductTests`、`TaxTests`、`HeadwayTests`、`ComplianceTests`。
- FIX-01 / FIX-02 / FIX-03 修改后需确认上述测试不回归（当前基线见 `CROSS_BORDER_WMS_P1.md` 记录的 170/170）。
