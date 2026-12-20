# OctopusERP 功能缺口需求清单

> **文档性质**：基于代码实测 + Roadmap 去重整理的功能缺口清单（不是 Roadmap 条目的复述）。
> **生成日期**：2026-11-26
> **口径**：只收录「代码里确实缺失、或清单标注完成但实际未实现」的项；已完成模块的历史未打勾子项不收录。
> **工作量标记**：S（半天～1天）/ M（2～5天）/ L（1～2周）/ XL（需独立排期），仅作相对规模参考。
>
> **⚠️ 优先级调整（2026-12-01）**：用户决定先做**跨境 WMS**，本清单所有未交付 FR 条目（FR-09/16/18/19/20～24 等）**整体后置、暂不排期**。
> 当前主线清单见 **[CROSS_BORDER_WMS.md](./CROSS_BORDER_WMS.md)**；其中 FR-18 / FR-24 的跨境能力已并入新清单（CB-04/05/18/25），不再单独推进。
> **P18 / MySQL 迁移（FR-20）仍排在所有事项最后**。

---

## 一、需求总览

| 编号 | 需求 | 类别 | 优先级 | 工作量 | 前置依赖 |
|---|---|---|---|---|---|
| ~~FR-01~~ ✅ | OMS 渠道管理前端（已交付，端口 5183） | 管理前端 | P0 | M | 无（淘宝 adapter 已就绪） |
| ~~FR-02~~ ✅ | FIN 财务管理前端（已交付，端口 5181） | 管理前端 | P1 | L | 无 |
| ~~FR-03~~ ✅ | HRM 人力资源管理前端（已交付，端口 5182） | 管理前端 | P1 | L | 无 |
| ~~FR-04~~ ✅ | 订单规则引擎（合单/拆单/预售/赠品，已交付） | OMS 中台 | P1 | L | FR-01 |
| ~~FR-05~~ ✅ | 库存分配规则引擎 + `oms_inventory_sync_rule`（已交付） | OMS 中台 | P1 | L | FR-04 |
| ~~FR-06~~ ✅ | WMS→渠道库存反向同步（含失败重试与差异告警，已交付） | OMS 中台 | P2 | M | FR-05 |
| ~~FR-07~~ ✅ | 售后流程细化（退/换/补/退款状态机，已交付） | OMS 中台 | P2 | M | FR-04 |
| ~~FR-08~~ ✅ | 风控 / 黑名单与人工复核（已交付） | OMS 中台 | P2 | M | FR-04 |
| FR-09 | 短信发送服务（仿真框架 + 发送记录已交付；真实通道待凭证） | 基础能力 | P1 | M | 阿里云/腾讯云 SMS 账号 |
| ~~FR-10~~ ✅ | 网关补齐 5 条路由（OA/PLM/UMC/OMS/HRM，已交付） | 架构一致性 | P1 | S | 无 |
| ~~FR-11~~ ✅ | PLM 补齐限流 + 操作日志 AOP（已交付） | 架构一致性 | P1 | S | 无 |
| ~~FR-12~~ ✅ | 审计日志统一落库 + 跨系统查询（网关统一落库 /octopus/audit） | 架构一致性 | P2 | L | 无 |
| ~~FR-13~~ ✅ | 全平台统一可观测性（网关 OTel Traces/Metrics + OTLP，链路贯穿） | 架构一致性 | P2 | L | 无 |
| ~~FR-14~~ ✅ | CI 前端矩阵补 UMC.H5 / OA.H5（已交付） | 架构一致性 | P2 | S | 无 |
| ~~FR-15~~ ✅ | 关键模块测试补强（FIN/HRM/Gateway/PLM，已交付） | 质量 | P2 | M | 无 |
| FR-16 | 京东 JOS adapter（仿真框架已交付；真实 JOS API 待凭证） | 渠道对接 | P1 | M | 京东开放平台账号 + API 权限 |
| ~~FR-17~~ ✅ | 拼多多 / 抖音小店 adapter（仿真模式框架已交付，凭证到位后接真实 API） | 渠道对接 | P2 | M | 各自开放平台凭证 |
| FR-18 | Shopify / Amazon SP-API adapter | 渠道对接 | P3 | L | 跨境店铺账号 |
| FR-19 | 生产安全加固（证书/HTTPS/外网收口） | 生产就绪 | P1 | M | 生产域名 + 证书 |
| FR-20 | MySQL 迁移（P99） | 生产就绪 | P3 | XL | FR-10/FR-12 完成后 |
| FR-21 | 多租户 SaaS 化 | 长期愿景 | P3 | XL | FR-20 |
| FR-22 | 移动原生 App（Capacitor） | 长期愿景 | P3 | XL | 无 |
| FR-23 | AI 赋能（智能审批/销售助理/预测） | 长期愿景 | P3 | XL | 无 |
| FR-24 | 国际化 + 跨境（i18n/多币种/多税制） | 长期愿景 | P3 | XL | FR-18 |

---

## 二、A 组｜管理前端缺失（P0–P1）

### FR-01 OMS 渠道管理前端 【P0 / M】✅ 已交付

> **2026-11-26 完成**：新建 `OctopusOMS/web/OctopusOMS.Web`（端口 5183），含渠道/店铺、手动拉单、适配器诊断、订单、SKU 映射、售后 6 个页面；OIDC `octopus-oms-web` 已种子。三前端 `npm run build` 全通过，浏览器实测 0 控制台错误，经 Vite proxy 调后端 200。详见工作日志。

- **现状**：9 个后端子系统只有 6 个有 Web UI（UMC/OA/PLM/CRM/WMS/MES）；Aspire 只注册了 8 个前端（5173–5180、5186）。ROADMAP 曾为财务/人力/订单中台预留 5181/5182/5183，从未建。**刚完成的淘宝 adapter 没有界面**——`/api/channel-sync/adapters`、`POST /api/channel-sync/sync/{shopId}`、`POST /api/channel-sync/shipment/{orderId}` 只能手敲命令触发。
- **要做**：新建 `OctopusOMS/web/OctopusOMS.Web`（Vite + Vue3），至少包含：渠道/店铺列表与绑定、手动触发拉单与结果回显、适配器诊断（`adapters` 端点）、发货/库存回写操作；接入 Aspire（端口 5183）与统一 OIDC 登录。
- **验收标准**：
  1. 页面能列出 THIRD-PARTY 渠道与各店铺，显示适配器状态和 `simulated`/`live` 模式；
  2. 点击「同步」能触发拉单并把新建/跳过数量回显，能在页面查看刚入库的订单；
  3. 未登录跳转统一登录页，登录后能拿到 token 正常调接口；
  4. `npm run build` 通过，纳入 CI 前端矩阵。
- **备注**：见效最快、承接刚完成的 P2 淘宝 adapter，建议作为下一项立即启动。

### FR-02 FIN 财务管理前端 【P1 / L】✅ 已交付

> **2026-11-26 完成**：新建 `OctopusFIN/web/OctopusFIN.Web`（端口 5181），含凭证（多分录）、科目、应收应付、期间月结、报表、概览 6 个页面；补种 OIDC `octopus-fin-web` 客户端（原缺失，5181 无法登录）。构建/CI/浏览器实测均通过。

- **现状**：FIN API（凭证、月结、算薪对接等）只能靠 Swagger/curl；无前端。
- **要做**：新建财务 Web（端口 5181），覆盖凭证录入/查询、科目余额、月结流程、应收应付；接 Aspire + OIDC。
- **验收标准**：核心凭证与月结流程可在页面完成闭环；构建/CI 通过；关键操作有权限校验。
- **风险**：财务复式记账逻辑测试仅 29 项（见 FR-15），上前端前建议先补测试。

### FR-03 HRM 人力资源管理前端 【P1 / L】✅ 已交付

> **2026-11-26 完成**：新建 `OctopusHRM/web/OctopusHRM.Web`（端口 5182），含员工档案、薪资核算、请假/KPI、概览 4 个页面；OIDC `octopus-hrm-web` 已种子。构建/CI/浏览器实测均通过。

- **现状**：HRM API（员工、薪资等）无前端；测试仅 11 项，为全平台最薄之一。
- **要做**：新建 HRM Web（端口 5182），覆盖员工档案、组织/岗位、薪资核算与发放记录；接 Aspire + OIDC。
- **验收标准**：员工与薪资核心流程可在页面完成；算薪结果可核对；构建/CI 通过。

---

## 三、B 组｜OMS 订单中台能力（P1–P2）

> 背景：TODO 里 P15「订单中台」标了 ✅，但规划子项实际一个都没落地，当前只是「接单→推 WMS→回传发货」的骨架。

### FR-04 订单规则引擎 【P1 / L】✅ 已交付

> **2026-11-30 完成**：新增 `oms_order_rule` 表 + `OrderRuleService` 规则执行器（按优先级/店铺/渠道匹配，JSON 条件与动作），`OrderService.CreateAsync` 接入合单（同买家同地址时间窗，同 SKU 累加数量并按加权均价重算）、拆单（件数/金额上限贪心分组）、预售（独立 `presale` 状态，付款后不进入待发货，需 `/api/order/{id}/activate-presale` 激活）、赠品（金额为 0、不参与总额）。新增 `/api/order-rules` CRUD 与启停端点；ADR-007 自愈补齐旧库新表与新列。前端 OMS.Web 新增「订单规则」配置页（含 JSON 条件/动作模板提示）与订单页「预售转正式」操作。OMS 测试 10 → 38 全绿，前端 vue-tsc + vite build 通过。

- **现状**：缺订单合并/拆单、预售、赠品规则；无规则配置入口。
- **要做**：新增规则模型与执行器，支持按店铺/金额/SKU 维度配置合单与拆单策略；预售订单单独状态机；赠品随单生成且不参与金额计算。
- **验收标准**：配置一条合单规则后，满足条件的多个渠道订单合并为一单；拆单规则可按仓库/SKU 拆分；预售单不会被误判为「待发货」；单元测试覆盖各分支。

### FR-05 库存分配规则引擎 + `oms_inventory_sync_rule` 表 【P1 / L】✅ 已交付

> **2026-11-30 完成**：新增 `oms_inventory_sync_rule`（规则，带 Version）、`oms_inventory_rule_audit`（追加写版本快照）、`oms_inventory_stock`（SKU×仓库可售/锁定）三表及 ADR-007 旧库自愈。`InventoryRuleService` 按店铺/渠道/SKU/优先级匹配 allocate 规则，按 `warehousePriority` 贪心分配并在订单创建事务内锁定库存；不足时 `block` 拦截下单或 `presale` 转预售且不锁库存。`OrderService.CreateAsync` 接入分配，订单记录 `WarehouseCode/AllocationRuleId`。`InventorySyncService` 打通 WMS 库存变动 → 库存账 → 渠道 adapter 回写（FR-06 基础链路）。新增 `/api/inventory` 规则 CRUD/审计/库存/WMS/渠道回写端点与 OMS.Web「库存规则」页。OMS 测试 38 → 43 全绿，前端构建通过。

- **现状**：无库存分配规则；规划中的 `oms_inventory_sync_rule` 表未建；库存只做 WMS 单向推单，不做渠道分配决策。
- **要做**：建表并支持按渠道/仓库/优先级分配可售库存；超卖拦截；与淘宝 adapter 的 `item.quantity.update` 打通。
- **验收标准**：多仓多渠道下按规则正确分配；库存不足时下单被拦截或转预售；规则变更有版本/审计记录。

### FR-06 WMS→渠道库存反向同步 【P2 / M】✅ 已交付

> **2026-12-01 完成**：在 FR-05 基础链路上补齐可靠性——新增 `oms_inventory_sync_event` 回写事件表（每次回写逐 SKU 落库，成功记 success、失败进 pending 队列，不丢事件）；`InventorySyncRetryCoordinator` + `InventorySyncRetryWorker`（BackgroundService，租约防并发、1/5/15/30/60 分钟指数退避、超 5 次转 manual_action）；`IInventorySyncAlertSink` 默认写 Warning 日志，配置 `Inventory:AlertWebhook` 后 POST 告警，连续 3 次失败或转人工时触发。重试时重新汇总当前可售库存，避免用旧快照回写。新增 `/api/inventory/sync-events` 查询与 `/retry` 手动重试端点；OMS.Web 库存页增加「回写事件」Tab。抽取 `IInventoryPushClient` 便于测试失败路径。OMS 测试 43 → 47 全绿。

- **现状**：FR-05 已打通「WMS 库存变动 → OMS 库存账 → 渠道 adapter 回写」基础链路，并有 `GET /api/channel-sync/mock/pushed-stocks` 回写记录可验证；尚缺失败重试队列与差异告警。
- **要做**：补失败重试与差异告警（可基于 Hangfire 或轻量重试表），并覆盖淘宝之外的更多渠道。
- **验收标准**：WMS 调整库存后，淘宝等渠道库存同步更新；同步失败有日志与重试，不丢事件。

### FR-07 售后流程细化 【P2 / M】✅ 已交付

> **2026-12-01 完成**：重写 `AfterSaleService` 为显式状态机 `pending → approved → processing → completed`（任意未完成后置 rejected/cancelled，非法转移被拒），支持 refund/return/exchange/supplement 四类型并做类型化金额校验（补发必须为 0、换货允许 0、退款/退货须 >0 且不超已付款）。新增 `oms_after_sale_item`（售后明细）、`oms_after_sale_audit`（追加写审计）与 ADR-007 自愈。完成联动：全额退款/退货把订单标 refunded 并登记 `FinanceVoucherNo`；退货按明细回补库存，换货/补发扣减库存并记录 `WmsOutboundOrderId`；部分退款不改订单状态。新增驳回/处理/取消/详情/审计端点；OMS.Web 售后页支持全状态机操作与详情/审计视图。OMS 测试 47 → 51 全绿。

- **现状**：售后只有 approve / complete 两个动作。
- **要做**：补齐退货、换货、补发、退款四种流程及状态机，与订单/库存/财务联动。
- **验收标准**：四种售后类型各有完整状态流转；退款金额与财务凭证对齐；库存回补正确。

### FR-08 风控 / 黑名单 【P2 / M】✅ 已交付

> **2026-12-01 完成**：新增 `oms_risk_blacklist`（买家/电话/地址，支持到期）、`oms_risk_rule`（高频/大额/异地，JSON 条件，动作 block/review）、`oms_risk_review`（人工复核队列）三表 + ADR-007 自愈。`RiskService.EvaluateAsync` 接入 `OrderService.CreateAsync`：黑名单直接拦截；规则命中 `block` 拒绝下单、`review` 把订单置 `risk_hold` 并生成复核单，复核通过放行到 created（需再支付才可下推 WMS）、复核驳回取消订单。新增 `/api/risk` 黑名单/规则/复核全套端点；OMS.Web 新增「风控复核」页（黑名单/规则/复核队列三 Tab），订单列表显示风控待复核状态。OMS 测试 51 → 56 全绿。

- **现状**：无黑名单、无风控规则。
- **要做**：买家/地址黑名单，异常下单（高频、大额、异地）拦截与人工复核队列。
- **验收标准**：命中黑名单的订单被拦截并进入复核；复核动作有审计记录。

---

## 四、C 组｜基础能力（P1）

### FR-09 短信发送服务 【P1 / M】✅ 已交付（仿真框架 + 发送记录；真实通道待凭证）
- **已交付（2026-12-01）**：UMC 新增 `ISmsProvider` + `SimulatedSmsProvider`（默认，无凭证自动启用）+ `CloudSmsProvider` 框架（凭证到位后接 SDK）；`SmsService` 统一验证码生成/校验（缓存存储，校验后失效防重放）与发送记录落库（`sys_sms_send_record`，手机号脱敏、验证码明文不落库）。API：`POST /api/sms/send-code`、`POST /api/sms/verify-code`、`GET /api/sms/records`、`GET /api/sms/provider`。忘记密码流程在账户有手机号时同步下发短信提醒。UMC 测试 168 → 172 全绿。
- **待凭证**：阿里云/腾讯云 SMS 账号 + 签名 + 模板 ID，接入 `CloudSmsProvider.SendAsync` 即可切真实通道。

---

## 五、D 组｜架构一致性（P1–P2）

### FR-10 网关补齐 5 条路由 【P1 / S】✅ 已交付

> **2026-11-30 完成**：`appsettings.json` 新增 `umc/oa/plm/hrm/oms` 五条 route + cluster（5001/5002/5003/5008/5009），自动纳入现有 JWT 鉴权、统一限流、访问日志与 `/health/full` 探测（ObservabilityService 从 clusters 读取拓扑，无需改代码）。新增 10 个测试验证前缀剥离、未认证 401；可观测性测试改为覆盖全部 10 个 cluster，避免工厂默认 stub 干扰断言。网关 19/19 全绿。

- **现状**：网关只配了 `/gw/{crm,wms,mes,fin}`；OA / PLM / UMC / OMS / HRM 未走网关。P3「外网请求收口走网关」实际要补 5 条路由，不只是改配置。
- **要做**：在 `OctopusGateway` 增加 5 条 route + cluster，沿用现有 JWT 验签、限流、访问日志策略。
- **验收标准**：5 个系统经 `:5100/gw/...` 均可访问；无 token 401、带 token 转发正确；原有 4 条路由无回归。

### FR-11 PLM 补齐限流 + 操作日志 AOP 【P1 / S】✅ 已交付

> **2026-11-30 完成**：新增 `Filters/OperationLogFilter.cs`（与 CRM/WMS/MES 同约定），全局注册 Action Filter；`Program.cs` 加 `AddFixedWindowLimiter("api")`（默认 100 次/60 秒，配置可覆盖）并对 `MapControllers` 应用；Product/Category 控制器 14 个关键写操作打 `[OperationLog]`。新增 `InfrastructureGuardTests`（限流 429、过滤器注册、写操作标注），PLM 38 → 41 全绿。

- **现状**：PLM 是 9 个系统里唯一没有 `RateLimiter` 的（进度快照写「全平台限流」不实）；也无操作日志 AOP。
- **要做**：参照其他系统加限流与操作日志过滤器。
- **验收标准**：高频请求触发 429；关键写操作有日志记录；已有功能无回归。

### FR-12 审计日志统一落库 + 跨系统查询 【P2 / L】✅ 已交付

> **2026-11-30 完成**：采用**网关统一落库**方案——FR-10 已让全部 9 个系统流量经 `/gw/{system}/**`，网关访问日志中间件统一写审计事件到 SQLite（`data/audit.db`，可配 `Audit:DbPath`）。统一事件模型含租户/系统/用户/操作/方法/路径/参数/状态/耗时/TraceId；只提供 Append 与 Query，追加写不可篡改。`/octopus/audit`（需认证）支持按系统/用户/操作/状态/时间筛选与分页；query 参数对 password/token/secret/key 脱敏。**设计取舍**：不在 8 个下游系统各加 HTTP 推送（避免耦合与丢日志），网关是唯一入口一处覆盖；UMC 原有 `sys_oper_log` 保留（其管理端继续使用），网关审计为跨系统统一视图。新增 5 个测试，网关 33/33 全绿。

> **2026-12-08 补充（UMC 审计补齐）**：网关审计只覆盖 `/gw/**`，而 UMC 管理端 Web 走 `/api`、SignalR 直连 `localhost:5001`，因此网关对 UMC 管理操作存在盲区。UMC 新增独立审计流水 `sys_audit_log`：`AuditLogFilter` 全局采集全部写请求（不依赖 `[Log]`），覆盖登录失败/改密/授权/配置等原盲区；`AuditSensitivity` 对 query/body/字段统一脱敏；`AuditSaveChangesInterceptor` 在 EF 写库前抓实体 before/after 快照；`ApplicationDbContext.SaveChanges` 拒绝审计行的修改与删除，服务层只暴露 Append/Query/Find。`GET /api/audit/list|detail|export` 复用 `monitor:operlog:list` 权限，CSV 上限 5000 条。`sys_oper_log` 保留作运维日志（可清理），两者职责分开。SQLite 走 SchemaUpgrader 自愈，MySQL 生产库补了幂等建表/建索引。UMC 测试 207 → 214 全绿。
>
> **边界**：网关 `/octopus/audit` 与 UMC `/api/audit` 仍是两套存储、两套端点，未做合并查询；GET 请求不采集；CSV 导出需要人工管控分发。

> **2026-12-08 补充（UMC RBAC 加固）**：审查发现授权链存在可直接提权的缺口——`RoleController` 的 `status/menu/dept`、`UserController` 的 `authRole`，以及 Dict/Menu/Post 的 12 个写端点均无任何 `[HasPermission]`，仅登录即可越权授权/改数据。逐项补齐：授权端点挂 `system:role:edit` / `system:user:edit`；Dict/Menu/Post 写操作挂对应 `*:add|edit|delete`。新增防提权与保护：内置 admin 角色不可删、不可改标识、不可禁用（Create/Update/Delete/UpdateStatus 均拦截）；非 admin 不能通过 `authRole` 授予 admin 角色；`authRole` 校验 roleId 格式与存在性并去重。缓存一致性：`Me()` 权限口径与 `Login` / 测试认证统一为 C+F（原来只取 F，刷新页面后页面级权限丢失）；角色授权变更同步失效角色下所有用户的权限缓存。UMC 测试 214 → 246 全绿（新增 32 个 RBAC 加固测试）。

- **现状**：仅 UMC 有 `OperLogFilter` + `sys_oper_log` 落库；OA 等系统的 `OperationLogFilter` 只写 `ILogger`，不落库、无跨系统查询能力。
- **要做**：统一审计事件模型与落库表（含租户/用户/操作/参数/结果/时间）；各系统写入；提供跨系统查询端点与筛选。
- **验收标准**：所有系统关键操作可查；支持按用户/系统/时间筛选；日志不可篡改（至少追加写）。

### FR-13 全平台统一可观测性 【P2 / L】✅ 已交付（网关）

> **2026-11-30 完成**：网关接入 OpenTelemetry 1.21.0 —— Traces（AspNetCore + HttpClient + Yarp activity + OTLP）+ Metrics（AspNetCore + HttpClient + Runtime + OTLP），服务名 `octopus-gateway`。OTLP endpoint 由 Aspire AppHost 自动注入 `OTEL_EXPORTER_OTLP_ENDPOINT` 指向 Dashboard；本地无 endpoint 时 exporter 静默跳过。健康检查/诊断路径不采样 trace，query string 不入 span，避免敏感信息泄露。W3C `traceparent` 经 YARP 透传下游，下游接入 OTel 后自动续链；审计事件记录同一 TraceId，可从审计反查链路。`/octopus/diagnostics` 新增 telemetry 状态快照。新增 3 个测试（诊断状态、traceparent 透传、审计 TraceId），网关 36/36 全绿。**边界**：下游 9 个 API 尚未各自接 OTel SDK，链路在网关侧完整并向内透传上下文，下游内部 span 待后续逐系统接入。

- **现状**：网关有 `/health/full` 与 diagnostics 快照，但全平台无 OpenTelemetry、无统一指标与链路追踪。
- **要做**：引入 OpenTelemetry SDK + OTLP 导出（Metrics/Traces），统一 TraceId 贯穿网关→下游；对接现有 Aspire Dashboard 或自建 collector。
- **验收标准**：一次跨网关请求可看到完整调用链；关键指标（QPS/延迟/错误率）可观测；无敏感信息入 trace。

### FR-14 CI 前端矩阵补 UMC.H5 / OA.H5 【P2 / S】✅ 已交付

> **2026-11-30 完成**：`.github/workflows/ci.yml` 前端矩阵补入 UMC.H5 / OA.H5（14 项），本地 `scripts/verify.sh` 早已包含。两个 H5 项目干净 lock 下 `npm ci + tsc` 均通过，无 lock 漂移。

- **现状**：CI 前端矩阵 9 项，漏了 UMC.H5 / OA.H5；后端 11 项齐全。
- **要做**：在 `.github/workflows/ci.yml` 前端矩阵增加两项。
- **验收标准**：PR 触发时两个 H5 项目被执行类型检查与构建；失败能阻断。

---

## 六、E 组｜质量补强（P2）

### FR-15 关键模块测试补强 【P2 / M】✅ 已交付

> **2026-11-30 完成**：FIN 新增 `VoucherBoundaryTests`（9 项：借贷双向/负数/全零/科目/作废/关账/筛选/多分录），50 → 60；HRM 新增 `PayrollBoundaryTests`（10 项：月份边界/精确税额公式/离职排除/审批状态机/KPI 分级），11 → 25；Gateway 新增 `GatewayEdgeTests`（9 项：匿名端点/CORS/未知路由/查询串透传）+ 审计与 OTel 测试，19 → 36；PLM FR-11 已补至 41。补测中发现并修复两个真实缺陷：网关 CORS 命名策略未生效（`UseCors()` 未带策略名）、访问日志/审计 user 在认证前读取恒为 anon。

- **现状**：测试密度严重不均——Gateway 9、HRM 11、FIN 29、PLM 38 vs UMC 168、OA 147、MES 135。财务复式记账、HRM 算薪这类**出错代价最高**的逻辑覆盖反而最薄。
- **要做**：为 FIN 记账/月结、HRM 算薪、Gateway 路由与验签、PLM 核心服务补单元与集成测试；设定最低覆盖率门槛。
- **验收标准**：四个模块测试数显著提升且覆盖核心分支；CI 加入覆盖率门槛；关键 Bug 场景有回归测试。

---

## 七、F 组｜Roadmap 既有未完成项（按原优先级）

### FR-16 京东 JOS adapter 【P1 / M】✅ 已交付（仿真框架）
- **已交付（2026-12-01）**：`JosChannelAdapter`（渠道码 `JD`）派生自 `SimulatedChannelAdapter`，注册进 `ChannelAdapterFactory`，覆盖拉单/发货回传/库存回写；诊断接口返回 `simulated`。OMS 测试 59 → 61 全绿（京东专项 + 原"不支持渠道"测试改用 AMAZON）。
- **待凭证**：京东开放平台账号 + API 权限，凭证到位后接真实 JOS API。

### FR-17 拼多多 / 抖音小店 adapter 【P2 / M】✅ 已交付（仿真框架）

> **2026-12-01 完成**：新增通用 `SimulatedChannelAdapter` 基类（确定性 3 笔仿真订单 + 发货/库存回写记录，覆盖 `IChannelAdapter` 全契约），派生 `PddChannelAdapter` / `DouyinChannelAdapter` 并注册进 `ChannelAdapterFactory`。诊断端点 `/api/channel-sync/adapters` 识别 `SimulatedChannelAdapter` 返回 `simulated` 模式与说明。凭证到位后子类可覆写拉单/发货/库存方法接真实开放平台 API，或沿用仿真模式运行（与淘宝 adapter 策略一致）。OMS 测试 56 → 59 全绿。
> **待外部条件**：真实平台凭证到位后接入 PDD / 抖音开放平台 API（当前无账号，按约定先落地仿真框架）。

### FR-18 Shopify / Amazon SP-API adapter 【P3 / L】
跨境店铺接入；需店铺账号，并依赖 FR-24 的多币种/税制能力。

### FR-19 生产安全加固 【P1 / M】
OpenIddict 生产签名/加密证书 `.pfx` 替换；`UseHttpsRedirection` + `UseHsts` 强制 HTTPS；外网请求经网关收口（依赖 FR-10）。**前置**：生产域名与证书到位。

### FR-20 MySQL 迁移（P99）【P3 / XL】
启用 EF Migrations（当前是 `EnsureCreated`，无迁移历史）；ADR-007 自愈守卫加 `Sqlite` 判断；生产切 MySQL 连接串；测试保持 SQLite `:memory:` 双轨。**已按用户约定排到最后**，依赖 FR-10/FR-12 完成。

### FR-21 多租户 SaaS 化 【P3 / XL】
全表加 `TenantId`；JWT 携带租户；查询自动过滤；计费引擎；开源/商业双轨。依赖 FR-20。

### FR-22 移动原生 App 【P3 / XL】
Capacitor 套壳 iOS/Android + 推送 + 离线打卡 + 扫码 + GPS 围栏。

### FR-23 AI 赋能 【P3 / XL】
智能审批摘要、销售助理 RAG 报价、库存时序预测、客户意向分析、智能客服。

### FR-24 国际化 + 跨境 【P3 / XL】
i18n 四语、多币种汇率、多税制、用户级时区、海外仓报关。与 FR-18 联动。

---

## 八、建议排期顺序

| 批次 | 需求 | 理由 |
|---|---|---|
| ~~**立即启动**~~ ✅ | ~~FR-01 → FR-10 → FR-11~~ 全部完成（2026-11-30） | 承接已完成的淘宝 adapter；网关路由与 PLM 限流/日志已交付 |
| ~~**第一批**~~ ✅ | ~~FR-02、FR-03、FR-09、FR-16~~ 仿真框架已交付 | 前端补齐 + 短信/京东仿真框架已交付（2026-12-01）；FR-19 安全加固仍需生产域名/证书 |
| ~~**第二批（架构/质量部分）**~~ ✅ | ~~FR-12、FR-13、FR-14、FR-15~~ 全部完成（2026-11-30） | 网关统一审计 + OTel + CI 矩阵 + 测试补强已交付 |
| ~~**第二批（剩余）**~~ ✅ | ~~FR-17~~ 仿真框架已交付 | FR-04～FR-08 全部交付，FR-17 拼多多/抖音仿真 adapter 已交付；真实 API 待平台凭证到位后接入 |
| **最后 / 长周期** | FR-18、FR-20 → FR-21、FR-22、FR-23、FR-24 | MySQL 迁移按约定压到最后，长期愿景独立排期 |

**说明**：
- FR-09/FR-16/FR-17 已按约定先用仿真模式落地框架（短信验证码/发送记录、京东 JOS、拼多多/抖音），真实通道待凭证到位后接入；FR-18/FR-19 仍受外部条件（凭证、域名、证书）制约。
- FR-20（MySQL）按用户明确要求排在最后，且是 FR-21 多租户的前置。

---

## 附：已确认完成、无需再做

P0 全部（冒烟 + 门户端到端验证，含 JWT `MapInboundClaims` 修复）、P1 Redis 全部、网关基础/可观测性端点、BPM 高级特性三批、P5–P17 各子系统、淘宝 adapter、FR-01～FR-03 三个管理前端、FR-10 网关 5 条路由、FR-11 PLM 限流与操作日志、FR-12～FR-15（网关统一审计/OTel/CI H5 矩阵/测试补强）。2026-11-26 全量回归 12 个项目 789 个测试全绿，可作为基线。
