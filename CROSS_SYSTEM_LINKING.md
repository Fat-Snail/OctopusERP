# 跨系统关联补齐方案（CROSS_SYSTEM_LINKING）

> 目标：让 PLM / OMS / WMS / FIN / CRM / MES 之间的业务对象**可互查、可跳转、可聚合**，而不是只存一个对方 ID。
> 背景：用户反馈"在 WMS 只能看到商品名，看不到 PLM 商品详情；PLM 也看不到实时仓储信息"。排查后发现这不是单点缺陷，而是**配置缺失 + 无聚合端点 + 无页面内跳转**三类问题叠加。

---

## 一、现状盘点

### 1.1 服务端口与前端地址

| 系统 | 后端 API | 前端 | 备注 |
|---|---|---|---|
| UMC | 5001 | 5173 | OIDC Authority，签发 JWT |
| PLM | **5003** | 5175 | 商品主数据 |
| CRM | 5004 | 5176 | |
| WMS | **5005** | 5177 | |
| MES | 5006 | 5178 | |
| FIN | **5007** | 5181 | |
| OMS | **5009** | 5183 | |
| OA / HRM | — | 5174 / 5182 | 本方案暂不涉及 |

### 1.2 现有跨系统能力

| 能力 | 实现 | 状态 |
|---|---|---|
| PLM 拉 WMS 库存汇总 | `CrossSystemService.GetStockAsync` → WMS `POST /api/inventory/by-products` | **代码存在但配置缺失，恒返回空** |
| PLM 拉 CRM 销量 | `CrossSystemService.GetSalesAsync` → CRM `POST /api/contract/sales-qty` | 同上 |
| WMS 推 CRM / MES / FIN / OMS / UMC | `WebhookSender.PostToXxx`，HMAC 签名头 | FIN / OMS 地址为空，静默跳过 |
| OMS 推 WMS（订单下发、库存同步、售后） | `OrderService` / `InventorySyncRetry` / `AfterSaleWebhookService` | `WmsBaseUrl` 为空，静默跳过 |
| 服务间鉴权 | HMAC-SHA256，`X-{Target}-Signature: sha256={hex}`；密钥取配置 | 已有统一模式，可复用 |
| 内部免 JWT 端点 | WMS `by-products`（`[AllowAnonymous]`）、PLM `/api/users/sync`（签名校验） | 可作为新增内部端点的范式 |

### 1.3 缺口清单

| # | 关联方向 | 状态 | 现在能拿到 | 缺什么 | 证据 |
|---|---|---|---|---|---|
| 1 | WMS → PLM 商品详情 | 断裂 | `PlmProductId` + 名称副本 | 图片、HS Code、材质、认证、成本、上下架状态；页面内无跳转 | `WmsInventory` 只有 `PlmProductId/ProductName/ProductCode/Spec/Unit`；WMS 无 `PlmBaseUrl` 配置 |
| 2 | PLM → WMS 实时仓储 | 断裂 | 本地静态 `ProductSku.Stock` | 分仓、库存属性、在途、锁定、库龄 | PLM `appsettings.json` 无 `Webhooks` 段；前端 0 处传 `withStock` |
| 3 | OMS 订单 → WMS 履约 | 仅 ID | `WmsOutboundOrderId` | 出库状态、面单、轨迹、清关进度 | OMS `OrderController` 无履约聚合端点 |
| 4 | WMS 出库 → OMS 订单 | 仅 ID | `OmsOrderId` + `PlatformOrderNo` | 渠道、买家、金额、售后状态 | `OutboundService` 无 OMS 反查 |
| 5 | FIN 凭证 → 业务单据 | 仅 ID | `SourceRef` 字符串 | 无法反查订单 / 出库单 / 计费明细 | FIN 无任何跨系统 HTTP 调用 |
| 6 | WMS → OMS / FIN 推送 | 断裂 | — | 库存共享推送、账单过账 | `OmsBaseUrl` / `FinBaseUrl` 为 `""` |
| 7 | WMS 海关档案 → PLM | 手工副本 | 前端手填 PLM 商品 ID | 与主数据无同步、无一致性校验 | `WmsCustomsProduct` 为独立副本表 |
| 8 | MES / CRM → PLM | 仅 ID | `PlmProductId` | 无商品详情聚合 | 工单、合同只存 ID |
| 9 | 出库明细 → PLM SKU | 断裂 | `PlmProductId` + 名称 | **实体无 `SkuCode` 字段**，明细无法精确关联 SKU | `WmsOutboundItem` 缺字段 |

---

## 二、根因

1. **配置缺失 + 静默降级**：跨系统地址未配时，`CrossSystemService` / `WebhookSender` / `InventoryPushService` 一律 `return` 空结果，不报错、不告警。功能"看起来存在"，实际从未生效，且无人察觉。
2. **只有 ID 与快照，没有聚合端点**：各系统把对方主数据存成"ID + 名称副本"，从未提供"给我这个商品的完整信息"的接口。
3. **前端零跨系统跳转**：唯一跨系统链接是 `ModuleRail.vue` 的模块导航栏，业务页面内没有任何"查看源单据/查看商品详情"入口。
4. **数据双份且会漂移**：PLM 本地 `ProductSku.Stock`（如 `TS-RED-M` = 200）与 WMS 真实库存（320 完税 + 40 待检 + 8 退货）互不相干，演示时两个数字直接冲突。

---

## 三、方案设计

### P0 · 配置打通与失败可见化（优先，收益最大）

**目标**：让已有的跨系统代码真正跑起来，并让"没配/不通"变成可见状态。

| 改动 | 内容 |
|---|---|
| PLM 配置 | `appsettings.json` 新增 `Webhooks: { WmsBaseUrl: "http://localhost:5005", CrmBaseUrl: "http://localhost:5004" }` |
| OMS 配置 | `Webhooks:WmsBaseUrl` 填 `http://localhost:5005` |
| WMS 配置 | `OmsBaseUrl` 填 `http://localhost:5009`；`FinBaseUrl` 填 `http://localhost:5007`；**新增** `PlmBaseUrl: "http://localhost:5003"` + `PlmSecret` |
| 失败可见化 | 配置缺失或调用失败时：启动日志 `Warning`；`/health/full`、`/octopus/diagnostics` 暴露 `crossSystem: [{ target, configured, reachable, lastError, lastCheckedAt }]` |
| PLM 前端 | 商品列表与详情请求加 `withStock=true`；"库存"列改为显示 WMS 实时数并标注来源；本地 `ProductSku.Stock` 明确标为"PLM 账面"或隐藏 |

**验收**：PLM 商品详情页能看到 WMS 真实库存；WMS 库存共享推送返回 `pushed` 而非 `skipped`；诊断端点能看出任一跨系统链路是否配置/可达。

---

### P1 · 商品详情双向聚合

**WMS 侧（读 PLM）**

- 新增 `PlmProductService`：走 `IHttpClientFactory` + `Webhooks:PlmBaseUrl`，超时 3s，失败降级返回 `null`（列表页不得因跨系统失败而白屏）。
- 新增端点：
  - `GET /api/plm/products/{plmProductId}` → 单个商品详情
  - `POST /api/plm/products/batch` → 批量（列表页用，避免 N+1）
- PLM 侧配套新增内部端点 `POST /api/product/internal/batch`：`[AllowAnonymous]` + `X-Plm-Signature` HMAC 校验（复用 `UserSyncController` 范式），返回商品 + SKU + 图片 + 跨境属性。
- 前端：库存 / 出库 / 跨境档案 / 质检 / 补货页加"商品详情"抽屉（图片、HS Code、申报要素、材质、认证、成本、上下架状态）与"在 PLM 打开"跳转（`http://localhost:5175/product/detail?id={id}`）。

**PLM 侧（读 WMS）**

- WMS 扩展现有 `POST /api/inventory/by-products`，新增明细模式返回：分仓、仓库名、`StockType`、数量、锁定、可用、在途、库龄分桶。
- PLM 新增 `GET /api/product/{id}/wms-stock` 聚合该商品的仓储明细。
- PLM 商品详情页新增"实时仓储"面板（分仓表格 + 库存属性分布 + 在途 + 库龄）。

**实体变更**

- `WmsOutboundItem` 补 `SkuCode` 字段：`WmsDbContext` 注册 + `EnsureSchema` 补列（ADR-007 列级自愈）+ 迁移按 `PlmProductId` 从库存表回填存量数据。
- `WmsInventory.ProductCode` 语义澄清：明确等同 PLM `SkuCode`，或新增独立 `PlmSkuCode` 字段避免混用。

**验收**：WMS 任一库存行可点开完整 PLM 商品信息；PLM 商品详情可看到分仓实时库存；跨系统一致性测试校验 `SkuCode` 与 PLM 主数据一致。

---

### P2 · 业务单据双向聚合

| 方向 | 端点设计 | 内容 |
|---|---|---|
| OMS 订单 → WMS 履约 | OMS `GET /api/orders/{id}/fulfillment` → WMS `GET /api/outbound/by-oms-order/{omsOrderId}` | 出库状态、面单、轨迹、清关进度、拦截状态 |
| WMS 出库 → OMS 订单 | WMS `GET /api/outbound/{id}/oms-order` | 渠道、店铺、买家、金额、售后状态 |
| FIN 凭证 → 源单据 | FIN `GET /api/vouchers/{id}/source` | 按 `SourceRef` 前缀路由到 OMS 订单 / WMS 出库单 / 计费账单，返回摘要 + 跳转链接 |
| MES / CRM → PLM | 复用 P1 的批量商品端点 | 工单、合同行显示商品规格与实时库存 |

**统一链接契约**（所有聚合端点共用）：

```json
"links": [
  { "system": "PLM", "type": "product", "id": 4, "label": "纯棉圆领 T 恤", "url": "http://localhost:5175/product/detail?id=4" },
  { "system": "OMS", "type": "order", "id": 12, "label": "OMS-CB-AMZ-DE-2601", "url": "http://localhost:5183/orders?id=12" }
]
```

前端提供统一 `<RelatedLinks>` 组件，各页面直接渲染，不再各写各的跳转逻辑。

---

## 四、统一约定（所有跨系统调用必须遵守）

1. **超时与降级**：默认 3s；失败返回 `null`/空并记录日志，**禁止**让调用方页面崩溃。
2. **鉴权**：服务间一律 HMAC-SHA256，签名头 `X-{Target}-Signature: sha256={hex}`；内部端点 `[AllowAnonymous]` + 签名校验，禁止裸奔。
3. **配置缺失必须可见**：不得静默 `return`；至少启动 Warning + 诊断端点暴露。
4. **禁止复制主数据**：跨系统只存业务键（`PlmProductId` / `SkuCode` / 平台订单号），名称等展示字段允许快照但**必须以源系统为准**，聚合时实时覆盖。
5. **批量优先**：列表页禁止逐行调用跨系统接口，必须批量端点；必要时加 60s 短缓存。
6. **新增字段走 ADR-007**：`EnsureSchema` 补列 + 存量数据迁移，重复执行无副作用。

---

## 五、验收标准

- [ ] `/octopus/diagnostics` 能看到全部跨系统链路的 configured / reachable 状态。
- [ ] PLM 商品详情页显示 WMS 分仓实时库存，且与 WMS 库存页数值一致。
- [ ] WMS 库存 / 出库 / 跨境档案页可打开完整 PLM 商品详情，并可跳转 PLM。
- [ ] OMS 订单详情可见出库状态、面单、轨迹；WMS 出库详情可见渠道、买家、金额。
- [ ] FIN 凭证可反查到源单据并跳转。
- [ ] `WmsOutboundItem.SkuCode` 落库且与 PLM 主数据一致（新增一致性测试）。
- [ ] 跨系统调用失败时，页面不白屏，诊断端点有错误记录。
- [ ] 既有测试全绿（WMS 231 / OMS 78 / FIN 60 / PLM），前端构建通过。

---

## 六、风险与约束

| 项 | 说明 |
|---|---|
| 演示数据口径冲突 | PLM 本地 `Stock` 与 WMS 库存不一致，P0 需明确"以 WMS 为准"，避免两个数字同时出现在页面 |
| 跨系统调用放大延迟 | 列表页必须批量 + 短缓存；跨系统不可达时不得拖慢主流程 |
| 认证扩散 | 新增内部端点必须带 HMAC 校验，禁止为图省事直接 `[AllowAnonymous]` |
| 历史坏 lock | 8 个 `package-lock.json` 永不提交，前端构建后需 `git checkout --` 恢复 |
| 提交策略 | 默认不提交，仅在用户明确要求时提交 |
| P18 / MySQL | 永远最后，本方案不触碰 |

---

## 七、建议实施顺序

1. **P0**（配置 + 可见性 + PLM 前端开 `withStock`）—— 成本最低，立刻能看到真实仓储数据。
2. **P1-WMS 读 PLM**（商品详情抽屉 + 跳转）—— 直接解决用户提出的第一个问题。
3. **P1-PLM 读 WMS 明细**（分仓实时仓储面板）—— 解决第二个问题。
4. **P1 实体变更**（`WmsOutboundItem.SkuCode`）—— 为后续 SKU 级关联铺路。
5. **P2**（订单/出库/凭证双向聚合 + 统一链接组件）—— 形成完整闭环。

每步完成后跑对应系统全量测试与前端构建，并更新本文件勾选状态。

---

## 八、实施记录（2026-12-05）

全部五步已落地，实际端点与设计略有收敛，以下为最终实现：

| 层 | 状态 | 实际落地 |
|---|---|---|
| P0 | ✅ | PLM/OMS/WMS appsettings 补齐地址；`OctopusCommon/Security/CrossSystemStatus.cs` 登记链路、启动 Warning、各系统 `/health/cross-system` 暴露状态；PLM 列表 `withStock=true`，库存列显示 WMS 实时数（本地 `Stock` 降级为 tooltip 对照）；`CrossSystemService` 记录调用结果 |
| P1a | ✅ | PLM `POST /api/product/internal/batch`（`X-Plm-Signature` HMAC，只读 DTO）；WMS `PlmProductService` + `GET /api/plm/products/{id}` / `POST /api/plm/products/batch`；WMS 库存页商品名可点开 `ProductDetailDrawer`（图片/属性/SKU/成本/上下架 + 跳转 PLM） |
| P1b | ✅ | WMS `GET /api/inventory/by-product/{id}/detail`（HMAC）返回分仓/库存属性/锁定/可用/在途/库龄；PLM `GET /api/product/{id}/wms-stock`；PLM 详情页新增"WMS 实时仓储"面板，SKU 表"库存"列改标"账面库存" |
| P1c | ✅ | `WmsOutboundItem.SkuCode` 经 ADR-007 补列 + 存量回填（按 PLM ID 从库存表/Spec/契约兜底）；链路明细与基础种子均写入；一致性测试校验与 `DemoScenarioCatalog.Lines` 一致 |
| P2 | ✅ | OMS `GET /api/order/{id}/fulfillment`、WMS `GET /api/outbound/{id}/oms-order`、FIN `GET /api/voucher/{id}/source`；统一 `OctopusCommon/Linking/RelatedLink.cs` 契约；`RelatedLinks.vue` 组件接入 OMS 订单详情与 FIN 凭证详情 |

**实际实现与设计的两点收敛**：
1. P2 的三个聚合端点使用各系统**已同步的业务键**（`WmsOutboundOrderId` / `PlatformOrderNo` / `SourceRef`）生成 links，**不发起跨系统 HTTP 调用**——避免 WMS/FIN 不可达时拖慢订单页，也符合"页面不白屏"约定。要查看对方主数据详情时通过 links 跳转。
2. WMS `by-product/{id}/detail` 与 PLM `product/internal/batch` 的签名消息分别是商品 ID 与请求 body（非查询串），避免 URL 编码歧义。

**测试与构建**：详见当日工作日志；四系统全量测试与前端构建结果以最终验收为准。

### 8.1 补充实施（2026-12-05 晚）

上一轮遗留的两项已补齐：

| 项 | 状态 | 实际落地 |
|---|---|---|
| MES/CRM → PLM 商品详情（缺口 #8） | ✅ | MES/CRM 各加 `PlmProductService`（HMAC + 3s 超时 + 降级）+ `GET /api/plm/products/{id}` / `POST batch`；MES `GET /api/workorder/{id}/plm-product` 聚合工单与商品；CRM `GET /api/contract/{id}/plm-products` 批量聚合合同明细商品；MES 工单商品列可点开详情抽屉、CRM 合同行"商品详情"按钮打开聚合抽屉；PLM appsettings 显式声明 `Webhooks:PlmSecret` |
| 网关聚合跨系统状态 | ✅ | PLM/OMS/WMS/MES/CRM/FIN 全部暴露 `/health/cross-system`（FIN 无出站链路返回空集）；网关 `/octopus/diagnostics` 在 `data.crossSystem` 并发探测全部 ReverseProxy 集群，输出 `configured` / `hasError` / `lastCheckedAt` 汇总，不回传 configKey、密钥值或错误详情；`CrossSystemDiagnostics:TimeoutMs` 默认 800ms，单个下游不可达只降级不拖垮端点 |

**服务间 PLM 内部接口密钥**：`Webhooks:PlmSecret` 在 PLM / WMS / MES / CRM 四处必须一致（`plm-shared-secret-dev`）；`InternalProductController` 在非 Development/Test 环境且未配置时返回 503，避免生产环境落到默认密钥。

**最终验收（2026-12-05）**：七系统全量测试 **652/652 全绿**（PLM 45、WMS 236、OMS 80、FIN 61、MES 138、CRM 54、Gateway 38）；六个前端 `vue-tsc` + `vite build` 全部通过（批量构建时 Vite 清空 `dist/assets` 触发安全删除阈值，改输出到临时目录验证通过）；MES/CRM 干净库 Seed 正常（3 工单 / 6 合同）；8 个历史坏 `package-lock.json` 0 改动，P18/MySQL 未触碰。
