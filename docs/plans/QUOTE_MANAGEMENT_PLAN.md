# CRM 报价管理模块规划

> **文档性质**：模块架构规划与开发规格（不是需求追踪；需求追踪见 [REQUIREMENTS_YIYOU_SIMULATION.md](../requirements/REQUIREMENTS_YIYOU_SIMULATION.md)，销售视角聚合见 [SALES_WORKBENCH_PLAN.md](./SALES_WORKBENCH_PLAN.md)）。
> **创建日期**：2026-12-18
> **触发来源**：用户指出当前 CRM 报价管理只是"展示结果列表"，要求按主流 CRM（Dynamics 365 / HubSpot / 纷享销客）的报价管理范式规划——核心不是打印工具，而是把**产品配置、取价规则、折扣权限、审批留痕**固化进系统，让销售在提交前就知道"能不能报、按什么价报、需要谁批"。
> **本轮决策**：① 生命周期采用 `草稿 → 激活 → 修订 → 关闭`，审批作为**激活前的门禁子状态**而非主状态；② 修订采用"同编码 + 递增版本号 + 原版 superseded 保留"；③ 价目表与折扣权限**规则前置**，规则内自动通过、规则外才进 OA 审批；④ 报价转订单默认**锁定定价**（可改数量、禁改单价）。
> **工作量口径**：S（半天～1 天）/ M（2～5 天）/ L（1～2 周）/ XL（独立排期）。

---

## 1. 目标与范围

### 1.1 要解决的问题

| 现状 | 目标 |
|---|---|
| 报价是"结果列表"，看不到为什么是这个价 | 提交前给出**预检结论**：能不能报、按什么价报、需要谁批 |
| 价格靠人拍板，无规则 | 价目表 + 取价规则 + 折扣权限矩阵写进系统 |
| 审批是 mock（`quoteId + 100000`），无规则路由 | 规则内自动通过，超限按金额/毛利/客户等级路由到 OA 审批人 |
| 无版本概念，改价直接覆盖 | 每次对外报价有版本、有审批意见、有价格依据，可追溯 |
| 转订单后价格可被随意改动 | 转订单默认锁定定价，改价需显式解锁并留痕 |

### 1.2 范围

**做**：报价生命周期与版本、价目表与取价、折扣权限与利润红线、审批路由与留痕、报价转订单定价锁定、报价工作台前端。

**不做（本轮）**：报价单 Word/PDF 模板导出、邮件发送、HubSpot 式多级顺序审批的自定义编排器（先用 OA 现有模板 + 规则路由）、阶梯价/数量折扣（预留字段）。

---

## 2. 现状盘点

### 2.1 已具备（可复用，不必重建）

| 能力 | 实现 | 说明 |
|---|---|---|
| 报价实体 | `CrmQuote` / `CrmQuoteItem` | 有 `InquiryId`、`CustomerId`、`Status`、`TotalAmount`、`Currency`、`ValidUntil`、`Terms`、`OaApprovalId`、`Items` |
| 商机载体 | `CrmInquiry` / `CrmInquiryItem` | 本系统用**询盘**承担商机角色，明细带 `PlmProductId` |
| 报价服务/接口 | `QuoteService` / `QuoteController` | 列表、详情、增删改、明细增删改、submit、confirm |
| 报价转合同 | `ContractService.CreateFromQuoteAsync` | 仅 `confirmed` 可转，复制明细与金额 |
| 审批回调 | `ApprovalCallbackController` | HMAC 验签，按 `OaApprovalId` 匹配报价/合同，已幂等 |
| OA 审批引擎 | `POST /api/approval/submit` + 模板 + `FlowEngine` | 审批人策略支持 `user` / `role`；审批完成自动 `PostToCrm("/api/approval-callback")` |
| 商品主数据 | `PlmProductService` | 快照含 SKU 的 `Price`（标准售价）与 `CostPrice`（成本）→ **成本线可直接取** |
| 客户维度 | `CrmCustomer` | `Level`(A/B/C)、`CustomerType`(customer/agent/franchisee)、`SourceChannel`、`BusinessModel`、`OwnerDeptId` → 价目表匹配维度现成 |
| 权限 | `CrmPermissions.QuoteManage` | 销售（editor）可管报价，common 无权限 |
| 前端 | `QuoteListView.vue` + `api/quote` | 列表 + 提交/确认按钮，TanStack Table |

### 2.2 缺口（对照目标能力）

| 缺口 | 说明 |
|---|---|
| **无激活/修订/关闭** | 现有状态是 `draft → pending_approval → approved/rejected → confirmed`，没有"对外正式版本"这一环，也没有关闭态 |
| **无版本模型** | 改价直接覆盖原记录，无 `RevisionNo`、无版本链，"到底按哪一版算"无法回答 |
| **无价目表** | 全仓库检索无任何 pricelist 实现；`UnitPrice` 由前端自由传入 |
| **无取价/成本/毛利** | 明细无 `ListPrice`、`CostPrice`、`DiscountRate`、`PriceSource`，报价页看不到利润 |
| **无折扣权限** | 无折扣上限、无毛利红线、无按角色/客户等级的权限矩阵 |
| **审批是假集成** | `SubmitAsync` 直接 `quoteId + 100000` 生成假审批 ID，不调 OA，无审批意见留痕 |
| **无"从商机带出"** | `CreateAsync` 只存 `InquiryId`/`CustomerId`，**不复制询盘明细**，销售仍需从零录入 |
| **无定价锁定** | 合同明细 `UnitPrice` 复制后可随意修改，无锁定标记与解锁留痕 |
| **无 OMS 通道** | `WebhookSender` 只有 WMS/MES/FIN/UMC，无 `PostToOms`（`Webhooks:OmsBaseUrl` 已在配置里） |

### 2.3 现存缺陷（P0 必须先修，否则后面全歪）

| 缺陷 | 现象 |
|---|---|
| 状态枚举前后端不一致 | 前端 `QuoteStatus = draft/submitted/confirmed/rejected/expired`；后端实际 `draft/pending_approval/approved/rejected/confirmed`。前端 `submitted`、`expired` 永不出现，`pending_approval`、`approved` 无处显示 |
| 列表查询参数不匹配 | 前端传 `pageNum/pageSize/keyword`，后端只认 `page/size/customerId/inquiryId/status` → **关键字筛选静默失效**，分页靠默认值碰巧可用 |
| 列表字段缺失 | 前端读 `inquiryCode`，后端 `QuoteListRow` 不返回 → 恒为空 |
| 客户名取值错误 | `QuoteListRow.CustomerName` 走 `Inquiry.Customer.CustomerName`，报价未关联询盘时客户名为空，而不是用 `Quote.CustomerId` |
| 总价计算有隐患 | `AddItemAsync` 用增量累加 `UpdateTotalAmount`，并发或异常下会与明细合计不一致；应统一走 `RecalcTotalAmountAsync` |

---

## 3. 目标设计

### 3.1 状态机：生命周期 + 审批门禁

主状态（生命周期，对外可见）：

```
draft ──激活──▶ active ──修订──▶ 新版 draft（RevisionNo+1）
  │                │                    │
  │                │                    └─激活──▶ active（原版置 superseded）
  │                ├──客户接受──▶ closed(accepted)
  │                ├──客户拒绝──▶ closed(rejected)
  │                └──过期──────▶ closed(expired)
  └──作废──▶ closed(cancelled)
```

| 状态 | 可编辑 | 说明 |
|---|---|---|
| `draft` 草稿 | ✅ 全部 | 自由增删产品、调价、改条款；尚未对外 |
| `active` 激活 | ❌ 只读 | 正式对外版本，可生成单据、分享 |
| `superseded` 被取代 | ❌ | 修订后原版本自动置此，**保留可查** |
| `closed` 关闭 | ❌ | 终态，不可再修订；`CloseReason = accepted/rejected/expired/cancelled` |

子状态（审批门禁，不进主状态）：

| `ApprovalStatus` | 说明 |
|---|---|
| `none` | 草稿未提交 |
| `auto_passed` | 规则内自动通过 |
| `pending` | 已提交 OA，等待审批 |
| `approved` / `rejected` | OA 回调结果，附审批意见 |

**关键守卫**：
- `active` 只能由 `draft` 且 `ApprovalStatus ∈ {auto_passed, approved}` 迁移；
- `superseded` 只能由"修订"动作产生，同一版本链同一时刻**最多一个 active**（唯一索引保证）；
- `closed` 为终态，任何迁移到 `closed` 后禁止再修订；
- 全部迁移写 `crm_quote_status_log`（谁、何时、从哪到哪、原因）。

> 设计理由：把审批做成子状态，避免出现"审批中"这种既非草稿也非正式的中间态——销售对外口径只有"草稿/正式/已关闭"三种，与主流 CRM 一致。

### 3.2 版本模型

| 字段 | 说明 |
|---|---|
| `RootQuoteId` | 版本链根（首版指向自身），用于串联全部版本 |
| `RevisionNo` | 版本号，首版 1，修订递增 |
| `QuoteCode` | 编码沿用现有 `QUO-yyyyMMdd-NNN`，**整条版本链共用** |
| 展示编码 | `QUO-20261218-001-R2`（编码 + 版本后缀） |
| `SupersededByQuoteId` | 被哪个版本取代，便于"当前生效版本"反查 |

修订动作 = 事务内：复制 active 版本主信息与全部明细 → 新 `draft`（`RevisionNo+1`）→ 原版本置 `superseded`。

### 3.3 定价引擎：规则前置

**价目表体系**

| 表 | 字段要点 |
|---|---|
| `crm_price_list` | `Code`/`Name`/`Currency`/`CustomerType`/`CustomerLevel`/`SourceChannel`/`BusinessModel`/`Region`(预留)/`Priority`/`EffectiveFrom`/`EffectiveTo`/`Status` |
| `crm_price_list_item` | `PriceListId`/`PlmProductId`/`SkuCode`/`UnitPrice`/`MinQty`(阶梯预留) |
| `crm_price_list_version` | 每次调价生成新版本快照，保留历史；价目表头指向当前生效版本 |

**取价优先级**（命中即停）：
1. 客户专属价目表（`CustomerId` 精确匹配）
2. 客户类型 + 等级
3. 客户类型
4. 默认价目表

同级多条取 `Priority` 高者，再取生效时间内最新版本。

**报价明细价格快照**（落库即冻结，不随价目表变动）：

| 字段 | 说明 |
|---|---|
| `ListPrice` | 价目表标准价 |
| `UnitPrice` | 实际报价 |
| `DiscountRate` | 折扣率 = 1 − UnitPrice/ListPrice |
| `CostPrice` | 成本快照（取自 PLM `CostPrice`，缺失则为空） |
| `MarginRate` | 毛利率 = (UnitPrice − CostPrice) / UnitPrice |
| `PriceSource` | `price_list` / `manual` / `negotiated` |
| `PriceListId` | 取价来源价目表，供追溯"按什么价报" |

**智能取价与预警**（P1 做前两项，P2 做第三项）
- 显示该客户**上次成交价**：从该客户历史合同明细按 `PlmProductId` 取最近一笔；
- **利润红线**：`UnitPrice < CostPrice` 或 `MarginRate < 阈值` → 明细标红并阻断激活；
- 相似客户价格区间：按同 `CustomerType`+`Level` 的历史成交价取 P25–P75（P2）。

**折扣权限矩阵** `crm_discount_policy`

| 字段 | 说明 |
|---|---|
| `Role` / `CustomerLevel` / `CustomerType` | 适用对象 |
| `MaxDiscountRate` | 最大折扣率（如销售 10%、主管 20%） |
| `MaxAmount` | 单笔金额上限（超出需升级） |
| `MinMarginRate` | 最低毛利率红线 |
| `ApproverRole` | 超限时路由到的审批角色 |

规则内 → 自动通过；规则外 → 进审批流。审批资源集中在例外。

### 3.4 审批路由

`crm_quote_approval_rule`：条件（折扣率 >、金额 >、毛利率 <、含非标件、特殊付款条件）→ 审批人（角色/用户）→ 顺序。

**激活前评估流程**：
1. 逐条明细计算折扣率与毛利率；
2. 匹配折扣权限矩阵与审批规则；
3. 全部未命中 → `ApprovalStatus = auto_passed`，可直接激活；
4. 命中任一条 → 调 OA `POST /api/approval/submit`（模板 ID 配置化），落真实 `OaApprovalId`，`ApprovalStatus = pending`；
5. OA 回调 `/api/approval-callback` → 写 `crm_quote_approval_log`（审批人、意见、时间、命中规则）并更新子状态。

**留痕三件套**：版本链（哪一版）+ 审批日志（谁批的、批语）+ 价格依据（价目表来源与折扣），全部可回溯。

### 3.5 报价转订单：锁定定价

| 通道 | 现状 | 规划 |
|---|---|---|
| 报价 → 合同 | 已有 `CreateFromQuoteAsync` | 放宽为 `active` + 客户接受即可转；复制时写入 `PriceLocked = true` |
| 报价 → OMS 订单 | 无 | P3：补 `WebhookSender.PostToOms`，按 `CreateOrderInput`（`ShopId`/`ExternalOrderNo`/客户信息/`Items[ChannelSkuCode, ProductName, Spec, Quantity, UnitPrice]`）下推；需先解决 `ShopId` 与 `ChannelSkuCode` 映射 |

**定价锁定规则**：转出的合同/订单明细 `PriceLocked = true` → 允许改数量、**禁止改单价**；确需改价必须显式解锁，解锁时提示"将造成报价与订单价格差异"并写审计日志。

---

## 4. 数据模型改动清单

**改造 `CrmQuote`**：`Status` 语义换为生命周期四态；新增 `RootQuoteId`、`RevisionNo`、`SupersededByQuoteId`、`ApprovalStatus`、`CloseReason`、`ActivatedAt`、`ClosedAt`、`ActivatedBy`、`PriceListId`、`SubtotalAmount`、`DiscountAmount`、`TotalCost`、`TotalMarginRate`。

**改造 `CrmQuoteItem`**：新增 `SkuCode`、`ListPrice`、`DiscountRate`、`CostPrice`、`MarginRate`、`PriceSource`、`PriceListId`、`IsNonStandard`(非标件标记)、`SortOrder`。

**新增表**：`crm_price_list`、`crm_price_list_item`、`crm_price_list_version`、`crm_discount_policy`、`crm_quote_approval_rule`、`crm_quote_approval_log`、`crm_quote_status_log`。

**存量迁移与自愈**（沿用项目既有 `EnsurePortalSchema` / `Backfill*` 幂等模式）：
- `pending_approval` → `draft` + `ApprovalStatus = pending`
- `approved` / `confirmed` → `active`（`confirmed` 且已转合同 → `closed(accepted)`）
- `rejected` → `draft` + `ApprovalStatus = rejected`（可继续改）
- 存量明细 `ListPrice` 回填为 `UnitPrice`、`PriceSource = manual`、`MarginRate` 按 PLM 成本回算
- 存量 8 条种子报价（`QUO-20260101-001/002`、`QUO-HIST-001~005`、`QUO-PENDING-001`）需一并映射

---

## 5. 接口设计

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | `/api/quote` | 列表，补 `keyword`/`status`/`revisionNo`/`rootQuoteId`/`onlyCurrent`（只看当前生效版本），返回 `inquiryCode`、正确客户名 |
| GET | `/api/quote/{id}` | 详情，含明细、审批日志、状态日志、版本链 |
| POST | `/api/quote` | 创建，**支持 `fromInquiryId` 自动带出**客户/币种/价目表/产品明细 |
| POST | `/api/quote/{id}/items/from-products` | 从其他商机/报价"获取产品"（**不自动查重**，返回疑似重复提示由人工确认） |
| PUT | `/api/quote/{id}` | 编辑（仅 draft） |
| GET | `/api/quote/{id}/precheck` | **提交前预检**：每行价格来源、折扣是否超限、毛利红线、是否需审批、审批人 |
| POST | `/api/quote/{id}/price` | 重新取价（按当前客户匹配价目表） |
| POST | `/api/quote/{id}/activate` | 激活（内部先跑审批评估；需审批则转 pending 并提交 OA） |
| POST | `/api/quote/{id}/revise` | 修订：生成新版本，原版 superseded |
| POST | `/api/quote/{id}/close` | 关闭（accepted/rejected/expired/cancelled） |
| GET | `/api/quote/{id}/versions` | 版本历史 |
| GET/POST/PUT | `/api/price-list`、`/api/discount-policy`、`/api/quote-approval-rule` | 规则配置（仅管理员） |

权限：新增 `crm:quote:approve`（审批/解锁定价）、`crm:pricelist:manage`（价目表维护），与现有 `crm:quote:manage` 区分。

---

## 6. 前端改造：从列表到工作台

**保留**：列表页（补状态筛选、版本列、"只看当前版本"开关、关键字搜索修复）。

**新增报价工作台** `/quote/:id`：

| 区域 | 内容 |
|---|---|
| 头部 | 编码 + 版本号、状态条（草稿/激活/已取代/已关闭）、可用动作按钮（激活/修订/关闭/转合同） |
| 明细表 | 产品选择器（走 PLM）、数量、**取价按钮**、标准价、折扣率、实际价、成本、毛利率（低于红线标红） |
| 规则面板 | 三段式回答：**能不能报**（权限/红线）、**按什么价报**（价目表来源、上次成交价）、**需要谁批**（命中规则与审批人） |
| 审批区 | 审批状态、审批人、意见、时间；提交审批按钮 |
| 版本历史 | 版本链列表，可切换查看任意历史版本（只读） |

草稿态可编辑，激活后整页只读，仅保留"修订""关闭""转合同"。

---

## 7. 分期落地

| 阶段 | 内容 | 工作量 |
|---|---|---|
| **P0 修缺陷 + 生命周期骨架** | 修 2.3 五项缺陷；状态机四态 + 审批子状态；版本模型与修订；编辑守卫；`crm_quote_status_log`；存量迁移自愈；报价工作台（可编辑/只读） | **L** · ✅ 已落地（2026-12-19） |
| **P1 取价与折扣** | 价目表三表 + 取价服务 + 价格快照字段；折扣权限矩阵；成本/毛利与利润红线；`precheck` 接口；规则面板前端 | **L** · ✅ 已落地（2026-12-19） |
| **P2 审批路由与留痕** | 审批规则表；真实对接 OA 提交（替换 mock）；审批日志；OA 侧报价审批模板；`crm:quote:approve` 权限 | **M** · ✅ 已落地（2026-12-19，OA 不可达时降级为本地待审批） |
| **P3 转订单与锁定** | 合同/订单定价锁定与解锁留痕；`PostToOms` + SKU/店铺映射；相似客户价格区间；报价单导出（可选） | **M～L** · ✅ 已落地（2026-12-19；导出未做，SKU 映射由调用方传入） |

> **实施状态**：P0~P3 已全量实现。CRM 117 项测试、OMS 124 项、OA 160 项、UMC 329 项全绿，CRM `vue-tsc` 通过；含存量库迁移冒烟测试（旧库列/表自愈 + 状态迁移幂等）。新增页面：`/quote/:id` 报价工作台、`/pricing/rules` 定价规则。新增接口见第 5 节；旧端点 `submit`/`confirm` 保留旧语义以兼容既有调用方。

**建议先做 P0**：当前前端契约与后端状态已经对不上，再往上叠规则只会放大返工。P0 完成后报价模块即具备"草稿可编辑、激活只读、修订留版本"的基本盘。

---

## 8. 风险与待决策点

| 项 | 说明 | 建议 |
|---|---|---|
| 状态语义变更 | 现有 `approved/confirmed/pending_approval` 被下游引用：种子数据（8 条报价用 `approved`/`pending_approval`）、`SalesPipelineFlowTests` 断言、BI 看板状态标签映射、前端枚举 | P0 先统一映射表，测试与看板标签同步改；合同/回款的同名状态属其他实体，不受影响 |
| 价目表维度 | 客户表无区域字段，`Region` 维度暂不可用 | 先按 客户类型 + 等级 + 渠道 + 业务模式 四维，区域留空 |
| OA 模板依赖 | 真实审批需 OA 侧先建"报价审批"模板并配审批人策略 | P2 启动前先在 OA 建模板，模板 ID 走配置 |
| 成本数据完整性 | PLM `CostPrice` 可为空，缺失时无法算毛利与红线 | 缺失时只提示"无成本数据"，不阻断；红线仅对有成本的行生效 |
| OMS 映射缺口 | `CreateOrderInput` 需 `ShopId` 与 `ChannelSkuCode`，CRM 侧无映射 | P3 前需明确店铺与渠道 SKU 映射来源，否则维持"报价→合同"单通道 |
| "获取产品"查重 | 用户明确要求系统不自动查重 | 只做提示，不做合并/去重，避免误删销售方案 |

---

## 9. 验收清单（P0）

1. 草稿可自由增删明细、改价、改条款；激活后整页只读，直接调接口改价返回"仅草稿可修改"。
2. 激活 → 修订 → 产生 R2 草稿，R1 状态为"已取代"且可查看；同一版本链同时只有一个激活版本。
3. 关闭后无法修订、无法激活。
4. 列表关键字搜索生效，状态筛选与后端一致，客户名对未关联询盘的报价也正确显示。
5. 每次状态迁移在状态日志中可查（操作人、时间、前后状态）。
6. 存量 8 条报价启动后自动映射到新状态，无脏数据。
7. CRM 全量测试 + `vue-tsc` 通过。

## 10. 演示入口（存量库自愈后）

重启 CRM API 后，存量报价会自动映射到新生命周期并回填明细。建议按下面入口验收：

| 报价单 | 自愈后状态 | 明细 | 用途 |
|---|---|---|---|
| `QUO-LS-C1` R1 | `closed`（客户接受，审批 approved） | 1 行：鸣潮·凡人联名盲盒 ×500，单价 68，成本 28 | 查看关闭终态、价格快照与版本链；不可激活符合设计 |
| `QUO-20260101-002` R1 | `draft` + 审批 `pending` | 2 行：iPhone 15 Pro / 小米 14 | 测预检、取价、激活、修订的完整生命周期 |
| `QUO-LS-C3` R1 | `closed` 或 `draft`（按存量状态） | 2 行：童趣系列两款，数量 0（按需订购） | 查看框架报价与按需数量口径 |

> 存量状态映射：`approved/confirmed → active`，`accepted → closed（客户接受）`，`submitted/pending_approval → draft + pending`，`rejected → draft + rejected`。明细为空的存量报价会按「合同明细 → 询盘明细 → 易潮玩演示契约」顺序幂等回填。
