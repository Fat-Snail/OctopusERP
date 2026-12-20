# WMS 跨境遗留项专项推进方案（FIX-04 / FIX-08）

> **编制日期**：2026-12-11
> **范围**：`WMS_CROSSBORDER_FIX_LIST.md` 中仅剩的两项——FIX-04（live 通道占位）、FIX-08（逆向跨境退货）。
> **定位**：这两项不是"实现层正确性缺陷"，而是**能力缺口 + 外部依赖**。前面 7 项（FIX-01/02/03/05/06/07/09）都能靠纯代码修复并用单测闭环；这两项无法在不接入真实凭证 / 不确认业务规则的前提下"修完"。若强行用假数据填充，会破坏 `CrossBorderOptions.Mode` 建立的 simulated/live 隔离原则——把仿真回执当成真实回执，风险比"显式不可用"更大。因此采用**分阶段推进 + 安全降级**策略。

> **进展（2026-12-11）**：**阶段 0 两项骨架均已落地并提交**（FIX-04 见 §2.3 阶段 0，FIX-08 见 §3.3 阶段 0），配套单测 24 例，WMS 全量 329/329 通过。后续阶段按凭证 / 业务口径到位情况启动。

---

## 一、依赖矩阵（真正的阻塞项）

| 项 | 需要具备 | 由谁提供 | 缺失时的安全行为 |
|---|---|---|---|
| FIX-04 渠道拉单 | 平台开放 API 凭证（如 Amazon SP-API：LWA Client ID/Secret + Refresh Token + Seller ID + Region）、SKU/订单字段映射 | 运营/平台账号负责人 | live 模式启动即失败并列出缺失凭证，**禁止回退 simulated** |
| FIX-04 国际面单 | 物流商账号（API Key + Account No + 面单模板/打印协议） | 物流/关务负责人 | 同上 |
| FIX-04 报关申报 | 清关行 / 单一窗口凭证、企业海关编码、申报要素映射 | 关务负责人 | 同上 |
| FIX-08 业务规则 | 退货类型（仅退款 / 本地退货 / 退运出境 / 返修再入境）、退税处理口径（冲销 / 免税 / 转内销）、是否保税退货入区 | 业务/财务 | 按保守默认（本地退货 + return 库存 + 不计退税）落地，规则确认后再开开关 |
| FIX-08 外部回执 | 进口报关行回执、退税申报系统对接（可能人工登记） | 关务/财务 | 单据先落 `draft`，回执字段留空，不伪造 `cleared` 状态 |

---

## 二、FIX-04 推进方案：live 通道从占位 → 凭证就绪即可切换

### 2.1 现状（代码事实）

- `CrossBorder/LiveProviders.cs` 三个 Provider 方法体均为 `throw new NotSupportedException`。
- `Program.cs:151-167` 已按 `CrossBorderOptions.Mode` 在 DI 解析时选择 simulated / live，切换点已经存在。
- `WebhookSender.cs:77-81` 已有 HMAC-SHA256 签名实现可复用；项目已注册 `IHttpClientFactory`。
- `CrossBorderController.Diagnostics` 已暴露组件实现名与 `ready` 标志，但 `ready` 目前只判断是不是 simulated。

### 2.2 目标形态

**"协议适配器可插拔 + 横切能力统一 + 凭证缺失即 fail-fast"**。真实平台协议差异收敛到 mapper 接口，凭证从配置读取，签名/重试/幂等/超时作为统一的横切基础，与具体平台解耦。

### 2.3 阶段拆解

**阶段 0 — 无外部依赖，可立即落地（本轮可交付）**

| 交付物 | 内容 | 验收标准 |
|---|---|---|
| `CrossBorder/LiveProviderOptions.cs` | 按 Channel / Shipping / Customs 分组的 Endpoint、ApiKey、ApiSecret、SignerType、Timeout、MaxRetries、IdempotencyHeader | 配置项有明确默认值；密钥不进入日志 |
| `CrossBorder/LiveCredentialValidator.cs` | 实现 `IValidateOptions<LiveProviderOptions>`；`Mode=live` 且凭证不全时启动失败，列出缺失项名称（不列值） | live + 空凭证 → 启动报错且信息可操作；simulated → 完全不受影响 |
| `CrossBorder/HttpLiveClient.cs` | HMAC-SHA256 签名、指数退避重试（仅对幂等错误）、确定性幂等键、超时（CancellationToken）、外部非 2xx → 结构化异常（含 status + body 摘要） | 自定义 `HttpMessageHandler` stub 单测覆盖签名头/重试次数/幂等键/超时/错误映射 |
| 三个 Live Provider 改造 | 注入 `HttpLiveClient` + options；请求/响应到现有契约的映射走 `IProtocolMapper` 扩展点；**凭证未配置仍显式失败** | 契约（`CrossBorderContracts.cs`）不变；不产生任何仿真数据 |
| `Diagnostics` 增强 | 每个组件显示 configured / ready / missingCredentials（只显示缺失项名） | live 凭证缺失时前端能直接看到缺什么 |
| 单测 `LiveProviderTests` | stub HTTP 验证上述横切能力 + 凭证校验 + diagnostics | 不依赖任何真实网络/凭证 |

**阶段 1 — 需平台凭证**：实现 `IAmazonChannelMapper`（SP-API 拉单 + 字段映射 + 限流令牌桶）。
**阶段 2 — 需物流商账号**：实现面单 mapper（含打印协议、地址校验）。
**阶段 3 — 需关务凭证**：实现报关 mapper（含申报要素、回执状态机）。
**阶段 4 — 灰度**：`Mode=live` 按 provider 粒度开关，先开面单再开拉单，保留 simulated 作为回归沙箱。

### 2.4 为什么阶段 0 值得先做

它把"尚未接入"从一句异常，变成**一条凭证到位即可启用的完整链路**：横切能力（签名/重试/幂等/超时/诊断/校验）与平台协议无关，先做不会浪费；且把"live 不能产生假数据"从约定变成强制校验。

### 2.5 阶段 0 实现说明（已完成）

- **文件**：新增 `CrossBorder/{LiveProviderOptions,LiveCredentialValidator,HttpLiveClient}.cs`；改造 `LiveProviders.cs`（占位异常 → 真实 HTTP 调用）、`CrossBorderContracts.cs`（`IsLive` + Live 配置段）、`Program.cs`（DI 注册）、`CrossBorderController.cs`（diagnostics 暴露凭证状态）。
- **横切能力**：HMAC-SHA256 / Bearer / none 三种签名；仅对 408/429/5xx 与网络异常做指数退避重试（4xx 业务错误不重试）；幂等键由 method+path+body 确定性生成；超时可配置；错误为 `LiveProviderException`（状态码 + 512 字摘要 + 原因码，不含凭证）。
- **fail-fast 边界调整**：原计划 `ValidateOnStart` 会让整个 WMS（含非跨境功能）因跨境凭证未配而启动失败，且 diagnostics 无法访问。实际改为——**启动不阻断但 diagnostics 明确报告 `credentialsReady=false` + 缺失项名；真正调用 live 通道时由 `HttpLiveClient.ValidateEndpoint` 抛 `credential_missing`，绝不回退 simulated**。既保护整体可用性，又守住"不伪造真实回执"底线。
- **测试**：新增 `LiveProviderTests` 10 例（凭证校验 4 + HTTP 横切 6，全用 stub HttpMessageHandler，零真实网络）；更新 `CrossBorderSandboxTests.LiveMode` 用例以匹配新契约。

---

## 三、FIX-08 推进方案：逆向跨境退货领域模型

### 3.1 现状（代码事实）

- `Entities.cs:1063-1091` 的 `WmsRma` 只有 `ReturnCountryCode` / `ReturnAddress`，无退货类型、退税、进口清关、返修再出境字段。
- `RmaService.ReceiveAsync` 统一走 `InboundService`，`StockType="return"`（非可售），这部分设计是对的，可复用。
- 已有可复用能力：`WmsCustomsDocument`（报关单据 + 监管 regime）、`WmsCustomsClearance`（清关状态机）、`WmsTaxRate`（税率表）、`StockLedgerService`（库存属性流转）。
- `RmaTests` 现有 3 例，覆盖创建/预约/收货幂等/return 库存，无跨境维度。

### 3.2 目标形态

把"退货"从一维的 `return` 库存，扩展成**按退货类型分流**的领域模型：

```
RMA 创建 → 退货类型判定
   ├─ 仅退款(refund_only)        → 无实物入库，关单
   ├─ 本地退货(local_return)     → 入库 return 库存（现有路径）
   ├─ 退运出境(reexport)         → 退货进口报关单据 → 清关 → 出境核销
   └─ 返修再入境(repair_return)  → 保税维修出境 → 再入境清关 → 回境入库
```

### 3.3 阶段拆解

**阶段 0 — 无外部依赖，可立即落地（本轮可交付）**

| 交付物 | 内容 | 验收标准 |
|---|---|---|
| `WmsRma` 字段扩展 | `ReturnMode`、`TaxHandling`、`DeclaredValue`、`Currency`、`HsCode`、`CustomsRegime`、`ImportClearanceId`、`RepairOutboundCode` | 字段有保守默认值；语义与现有 `Status` 解耦 |
| ADR-007 自愈列 | `WmsDbSeeder` 自愈列表为新字段补列，存量库重启自动补齐 | 存量库补列测试通过 |
| `RmaService` 状态机扩展 | 在 `estimated→...→closed` 主线外，增加跨境节点（报关中 / 清关中 / 已清关），按 `ReturnMode` 决定可达状态 | 非法跃迁被拒；现有主线不回归 |
| 退货进口报关单据生成 | 复用 `CustomsDocumentService`，`DocType=return_import_declaration`，按 RMA 明细生成 `DeclareJson`，状态 `draft` | 生成幂等；单据与 RMA 双向可查 |
| 库存去向 | `refund_only` 不入库；其余保持 `return` 库存；`repair_return` 预留再入境入库关联字段 | 各模式库存方向可测 |
| 单测 `RmaCrossBorderTests` | 覆盖四类型的字段校验、状态机、报关单生成、库存去向、幂等 | 现有 `RmaTests` 3 例不回归 |

**阶段 1 — 需业务规则确认**：退税/免税计算规则（复用 `WmsTaxRate`，按 `TaxHandling` 分流），财务确认口径后实现。
**阶段 2 — 需关务对接**：进口清关回执落地（复用 `WmsCustomsClearance`，`released` 时联动库存属性，与 FIX-05 的 bonded→duty_paid 同构）。
**阶段 3 — 前端**：RMA 表单增加退货类型 / 退税方式 / 申报信息字段。

### 3.4 为什么阶段 0 值得先做

它把"跨境退货无处记录"变成**结构化的、可查询的、可按类型分流的数据模型**，且完全不依赖外部凭证。业务规则一旦确认，只需在已建好的字段和状态机上补逻辑，不用推倒重来。

### 3.5 阶段 0 实现说明（已完成）

- **文件**：`Entities.cs`（WmsRma + 8 字段）、`WmsDbSeeder.cs`（ADR-007 自愈列）、`CustomsDocumentService.cs`（`GenerateReturnImportAsync`）、`RmaService.cs`（四类模型规范化 + 报关门面 + refund_only 分流）、`RmaController.cs`（`POST /api/rma/{id}/import-doc`）；前端 `api/rma/index.ts` 与 `views/rma/RmaView.vue` 同步。
- **四类模型**：`local_return`（本地退货，默认）/ `refund_only`（仅退款，不入库）/ `reexport`（退运出境）/ `repair_return`（返修再入境）；税务处理 `none`（默认，不计退税）/ `refund` / `exempt` / `domestic`，非法值安全回退默认。
- **保守默认**：创建时申报价值缺失填 0（不臆造金额）、币种取仓库币种、监管方式非法回退 9610；退货进口报关单据恒为 `draft`（不伪造清关放行）。
- **幂等**：同一 RMA 的进口报关单最多一张（`ImportCustomsDocId` 关联 + 复查）。
- **测试**：新增 `RmaCrossBorderTests` 14 例（规范化 9 + 创建默认 1 + 报关 2 + refund_only 1 + 存量补列 1）；现有 `RmaTests` 3 例不回归。

---

## 四、建议顺序与里程碑

| 顺序 | 内容 | 前置条件 | 相对工作量 |
|---|---|---|---|
| M1 | FIX-04 阶段 0 + FIX-08 阶段 0（均为无外部依赖骨架） | 无，可立即开始 | 中（两项合计约 2~3 个修复批次） |
| M2 | FIX-08 阶段 1（退税规则） | 财务确认退税口径 | 小~中 |
| M3 | FIX-08 阶段 2（进口清关回执） | 关务系统对接方式 | 中 |
| M4 | FIX-04 阶段 1~3（三类协议适配器） | 平台 / 物流商 / 关务凭证到位 | 大（逐平台递增） |
| M5 | FIX-04 阶段 4（灰度切换） + FIX-08 阶段 3（前端） | M4 完成 + 沙箱联调 | 中 |

**关键原则**：M1 不等待任何外部输入；M2~M5 严格按凭证/规则到位情况启动，不用猜测填补空白。

---

## 五、需要你确认 / 提供的输入

1. **推进深度**：本轮是否先落地 M1（两项阶段 0 的骨架 + 单测），还是只保留本方案、等凭证/规则齐备后集中实施？
2. **FIX-04 目标平台**：优先接哪家（Amazon / Shopify / 其它）？ determines 阶段 1 的 mapper。
3. **FIX-08 业务口径**：退货类型是否采用上文四类？退税处理默认走哪种（建议先"不计退税/免税"保守默认）？
4. **推送**：当前累计 7 个待推送提交（含 FIX-07/09），本机无 GitHub 凭据，仍需你手动 `git push origin main`。

---

## 六、风险与约束

- **不得伪造回执**：任何阶段都禁止让 live 模式在无凭证时回退 simulated；禁止为清关/退税生成 `cleared` / `refunded` 的假状态。
- **配置安全**：密钥只从配置/环境变量读取，不入库、不进日志、不出现在 diagnostics 响应。
- **回归底线**：每个阶段完成后跑 WMS 全量测试（当前基线 305/305）+ 前端 `vue-tsc`，不允许以新增能力破坏既有跨境闭环。
- **独立提交**：每个阶段单独提交，便于审阅与回滚；沿用现有 pre-commit 对 lock 文件的门禁。
