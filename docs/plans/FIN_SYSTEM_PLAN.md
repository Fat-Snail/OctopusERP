# OctopusFIN 标准财务系统规划

> **文档性质**：FIN 模块的架构规划与开发规格（不是需求追踪，需求追踪见 [REQUIREMENTS_YIYOU_SIMULATION.md](../requirements/REQUIREMENTS_YIYOU_SIMULATION.md)）。
> **创建日期**：2026-12-16
> **触发来源**：用户反馈"FIN 还是太简单了，没有针对不同用户的 BI，譬如集团总裁的视角、业务员视角、会计人员的视角"。
> **本轮决策**：① BI 维度底座采用**分录扩展业务维度**；② 交付范围 = **规划文档 + 角色化 BI + 成本核算**。
> **工作量口径**：S（半天～1 天）/ M（2～5 天）/ L（1～2 周）/ XL（独立排期）。

---

## 1. 现状盘点

FIN 并非"没有"，而是**总账骨架齐全、但缺三样东西**。

### 1.1 已具备（无需重建）

| 能力 | 实现 | 说明 |
|---|---|---|
| 总账 | `FinAccount` / `FinVoucher` / `FinVoucherEntry` / `FinPeriod` + `ClosingService` | 科目、凭证（draft/posted/void）、分录、期间、月末结账 |
| 应收应付 | `FinArInvoice` / `FinArReceipt` / `FinApInvoice` / `FinApPayment` | 发票、收款、付款，含 `CrmContractId` / `MesPurchaseOrderId` 回链 |
| 法定报表 | `ReportsService` | 试算平衡、资产负债表、利润表、现金流量表（简化）、阿米巴经营报表 |
| 税务 | `FinTaxReturn` + `TaxService` | 申报、税额计算 |
| 银行 | `FinBankAccount` / `FinBankStatement` + `BankService` | 账户、流水 |
| 维度 | `FinVoucher.OrganizationId`、`FinVoucherEntry.ProfitCenterId` | 组织 + 利润中心（阿米巴） |
| 权限 | `FinPermissions` + `FinPermissionService` | 角色→权限码，admin / 记账员（editor）/ 普通员工（空集，fail-closed） |

### 1.2 三个缺口

**缺口一：没有角色化视图。** `HomeView.vue` 对所有角色是同一个页面，仅按权限码过滤卡片（当前期间/科目数/待过账凭证/应收未结）。总裁看不到经营全貌，业务员看不到自己的业绩，会计看不到待办——**所有人看到的都是"财务系统的通用入口"，而不是"我这个岗位该看什么"**。

**缺口二：分录缺业务维度。** `FinVoucherEntry` 只有 `ProfitCenterId`。没有客户、产品、业务员、渠道、合同维度，导致：
- 做不了业务员视角（"我的业绩/回款"无从过滤）
- 做不了总裁的多维下钻（按渠道/产品/客户看收入毛利）
- 做不了客户盈利能力、产品毛利分析

**缺口三：没有成本核算。** 全库无成本对象、成本项目、产品成本、COGS 结转。`Products.Cost`（28/18/22）是契约里拍脑袋的 Mock 值，**与 BOM 卷积结果严重不符**：

| 产品 | BOM 材料成本 | 工序标准工时 | 人工+制费（按费率 Mock） | **卷积标准成本** | 契约 `Cost` | 偏差 |
|---|---|---|---|---|---|---|
| 鸣潮联名盲盒 | ¥10.38 | 155 秒 | ¥1.29 + ¥2.58 | **¥14.25** | ¥28 | **+96%** |
| 童趣·霹雳赛车 | ¥17.95 | 133 秒 | ¥1.11 + ¥2.22 | **¥21.28** | ¥18 | **−15%** |
| 童趣·艾莎玩偶 | ¥15.79 | 165 秒 | ¥1.38 + ¥2.75 | **¥19.92** | ¥22 | +10% |

> 霹雳赛车尤其说明问题：契约成本 ¥18 **低于材料成本 ¥17.95 + 人工制费**，等于卖一单亏一单而系统毫不知情。没有成本核算，毛利、净利、定价、提成全部建立在错误的成本假设上。

### 1.3 明确不在本轮范围

固定资产卡片与折旧、预算管理、合并报表（集团抵销）、资金预测、坏账计提——见第 7 节后续阶段。

---

## 2. 标准 FIN 模块全景与差距矩阵

| # | 模块 | 标准能力 | 现状 | 差距 | 本轮 |
|---|---|---|---|---|---|
| 1 | 总账 GL | 科目、凭证、期间、结账 | ✅ 完整 | — | — |
| 2 | 应收 AR | 发票、收款、账龄、坏账 | ✅ 账龄已补；坏账计提留 Phase 3 | 中 | 账龄 ✅ |
| 3 | 应付 AP | 发票、付款、账龄、付款计划 | ✅ 账龄与付款计划已补 | 中 | 账龄 ✅ |
| 4 | 成本核算 | 成本对象、成本项目、卷积、COGS | ❌ 无 | **大** | **Phase 1** |
| 5 | 角色化 BI | 按岗位定制的指标看板 | ❌ 无（单一首页） | **大** | **Phase 1** |
| 6 | 多维分析 | 客户/产品/业务员/渠道/合同维度 | ❌ 仅组织+利润中心 | **大** | **Phase 1** |
| 7 | 法定报表 | 试算、BS、IS、CF | ✅ 完整 | — | — |
| 8 | 管理报表 | 阿米巴、利润中心 | ✅ 已有 | — | — |
| 9 | 税务 | 申报、税额 | ✅ 已有 | — | — |
| 10 | 银行/资金 | 账户、流水、对账 | 🟡 缺资金预测 | 小 | Phase 3 |
| 11 | 固定资产 | 资产卡片、折旧、处置 | ❌ 仅 1601 科目 | 大 | Phase 2 |
| 12 | 预算管理 | 编制、执行、对比、滚动 | ❌ 无 | 大 | Phase 2 |
| 13 | 合并报表 | 组织抵销、合并 BS/IS | ❌ 仅有 `IsPrimary` 标记 | 大 | Phase 3 |

---

## 3. 角色化 BI 设计

### 3.1 角色模型

`FinPermissionService` 的注释已预留扩展点："将来要区分会计/出纳/财务主管时，补一张本地用户角色镜像表并覆写 `GetLocalRolesAsync`"。本轮按此落地：

- 新建 `fin_user_role`（本地角色镜像表）：`UmcUserId` + `FinRole` + `Status`
- `FinPermissions` 新增 BI 权限码与角色映射；判定链路不变（UMC JWT → 本地角色表 → 权限码）
- 角色：`ceo`（集团总裁）、`sales`（业务员）、`accountant`（会计）；`admin` 可见全部看板
- 角色是**数据视角**，不是权限放大器：`sales` 只能看自己的数据（服务端按 `SalesRepId = 当前用户` 强制过滤），不依赖前端传参

### 3.2 总裁视角（`ceo`）

关注：**赚了多少、钱在哪、风险在哪**。

| 指标 | 口径（唯一事实源） | 数据来源 |
|---|---|---|
| 营业收入 | 科目 `6001` 已过账贷方发生额 | `fin_voucher_entry` |
| 营业成本 | 科目 `6401` 已过账借方发生额 | 同上 |
| 毛利 / 毛利率 | 收入 − 成本；毛利 ÷ 收入 | 计算 |
| 净利润 | 利润表口径（收入 − 费用，含未结转损益） | `ReportsService` |
| 现金余额 | `1001` + `1002` 借方余额 | 同上 |
| 应收未收 / 逾期 | Σ(`amount` − `receivedAmount`)；账龄分档 | `fin_ar_invoice` |
| 应付未付 | Σ(`amount` − `paidAmount`) | `fin_ap_invoice` |
| 收入趋势 | 按期间/月的收入、成本、毛利 | 分录按期间聚合 |
| 渠道排行 | 按 `ChannelId` 维度聚合收入与毛利 | 分录维度 |
| 产品排行 | 按 `ProductId` 维度聚合收入、成本、毛利率 | 分录维度 |
| 客户 Top10 | 按 `CustomerId` 聚合收入、毛利、应收余额 | 分录 + AR |
| 业务员排行 | 按 `SalesRepId` 聚合业绩、回款率 | 分录 + AR |

### 3.3 业务员视角（`sales`）

关注：**我的业绩、我的回款、我的客户**。服务端强制 `SalesRepId = 当前用户`。

| 指标 | 口径 |
|---|---|
| 我的订单额 | 归属我的收入分录合计 |
| 已回款 / 未回款 | 我的 AR 发票 `receivedAmount` / 余额 |
| 回款率 | 已回款 ÷ 订单额 |
| 客户数 / 新增客户 | 维度去重计数 |
| 客户明细 | 每个客户的订单额、应收余额、最近交易日 |
| 产品结构 | 按 `ProductId` 拆我的销量与金额 |
| 提成基数 | 收入 − 对应成本（毛利口径，可配置系数） |
| 待办 | 逾期应收、即将到期的月度订购（对接 CRM 23 日提醒） |

### 3.4 会计视角（`accountant`）

关注：**账做完了吗、账平不平、有什么要处理**。

| 指标 | 口径 |
|---|---|
| 待过账凭证 | `status = draft` 计数与金额 |
| 当前期间状态 | open / closed，是否可记账 |
| 试算平衡 | 借贷合计差额、`IsBalanced` |
| 资产负债表平衡 | 资产 − 负债 − 权益 |
| 待收款 / 待付款 | 未结 AR / AP 笔数与金额 |
| 银行未达账项 | 流水未匹配笔数 |
| 税务待办 | 待申报期间、应纳税额 |
| 异常预警 | 借贷不平、期间已关仍有草稿、负库存成本、AR 逾期超阈值 |
| 凭证来源分布 | 按 `Source`（crm-ar / mes-ap / manual）统计 |

### 3.5 看板接口设计

```
GET /api/bi/ceo?periodId=&organizationId=      总裁看板
GET /api/bi/sales?periodId=                    业务员看板（服务端强制本人）
GET /api/bi/accountant?periodId=               会计看板
GET /api/bi/role                               当前用户的 FIN 角色（前端分流用）
```

统一响应：`{ code, msg, data: { kpis: [...], charts: [...], tables: [...], alerts: [...] } }`，前端按角色渲染三套视图，`HomeView` 变为角色分发器。

---

## 4. 维度底座设计

### 4.1 为什么加在分录而不是凭证头

一张凭证可能包含多个业务对象（混合订单、批量付款）。维度放分录才能做到"同一凭证内不同分录归属不同客户/产品"，这是多维会计的标准做法。`ProfitCenterId` 已在分录上，保持一致。

### 4.2 表结构变更

`fin_voucher_entry` 新增 5 列（均可空，null 表示未分配）：

| 列 | 类型 | 说明 | 关联 |
|---|---|---|---|
| `CustomerId` | `long?` | 客户维度 | CRM `crm_customer` |
| `SalesRepId` | `long?` | 业务员维度 | UMC `sys_user` |
| `ProductId` | `long?` | 产品维度 | PLM `plm_product`（契约固定 ID 9001-9003） |
| `ChannelId` | `long?` | 渠道维度 | OMS `oms_channel` |
| `ContractId` | `long?` | 合同维度 | CRM `crm_contract` |

索引：`SalesRepId`、`CustomerId`、`ProductId` 各建单列索引（BI 高频过滤）。跨库关联沿用现有约定——**固定 ID 契约，不做跨库查询**。

### 4.3 写入点

| 来源 | 位置 | 维度 |
|---|---|---|
| AR 发票/收款 | `ArService` → `VoucherEntryInput` | CustomerId / SalesRepId / ProductId / ChannelId / ContractId |
| AP 发票/付款 | `ApService` → `VoucherEntryInput` | （采购侧）ProductId 填物料对应成品或留空 |
| 手工凭证 | `VoucherService` | 可选填 |
| 种子 | `FinDbSeeder` | 全维度回填 |

`VoucherEntryInput` 扩展为带 5 个可选参数，**保持向后兼容**（现有调用方不传即为 null）。

### 4.4 存量库自愈

FIN 用 `db.Database.EnsureCreated()`，**无 EF Migrations**——`EnsureCreated` 对已存在的表不会加列。因此必须实现显式自愈：

- 启动时检测 `fin_voucher_entry` 是否含新列，缺失则 `ALTER TABLE ADD COLUMN`
- 幂等、只加不改、可重复执行
- 回填：存量易潮玩凭证按 `SourceRef`（`AR-LS-*` / `AP-EY-*`）匹配契约补维度；其余历史凭证保持 null（BI 按"未分配"归类，不丢数据）

---

## 5. 成本核算设计

### 5.1 成本对象与成本项目

- **成本对象**：产品（SKU），本轮三款；后续可扩展到批次/订单
- **成本项目**：直接材料、直接人工、制造费用

### 5.2 卷积算法

```
直接材料 = Σ( BOM 用量 × (1 + 损耗率) × 物料最新采购单价 )
直接人工 = Σ( 工序标准工时秒 ÷ 3600 × 人工小时费率 )
制造费用 = 直接人工工时 × 制造费用率（元/工时）
标准成本 = 直接材料 + 直接人工 + 制造费用
```

参数（契约 Mock，可改）：人工小时费率 `¥30/h`、制造费用率 `¥60/工时`。

**数据来源全部在契约内**（跨库取数的既有约定）：

| 输入 | 契约字段 |
|---|---|
| BOM 用量、损耗率 | `Manufacturing[].Lines`（`BomLineSpec`） |
| 工序标准工时 | `Manufacturing[].Operations`（`OperationSpec.CycleSec`） |
| 物料采购单价 | `Purchases[].Lines`（`PurchaseLineSpec.UnitPrice`） |

### 5.3 三款产品卷积结果（可验证）

| 产品 | 直接材料 | 直接人工 | 制造费用 | **标准成本** | 售价 | 毛利率 |
|---|---|---|---|---|---|---|
| 鸣潮联名盲盒 | 10.38 | 1.29 | 2.58 | **14.25** | 68 | 79.0% |
| 童趣·霹雳赛车 | 17.95 | 1.11 | 2.22 | **21.28** | 45 | 52.7% |
| 童趣·艾莎玩偶 | 15.79 | 1.38 | 2.75 | **19.92** | 52 | 61.7% |

> 材料成本明细：盲盒 = 白胚 8.0×1.03 + 彩盒 1.5×1.02 + 贴纸 0.3×2×1.01；赛车 = 白胚 15.0×1.03 + 吸塑 2.2×1.02 + 贴纸 0.25×1.01；艾莎 = 白胚 12.0×1.04 + 礼盒 3.0×1.02 + 贴纸 0.25×1.01。

### 5.4 表设计

| 表 | 用途 | 关键字段 |
|---|---|---|
| `fin_cost_object` | 成本对象 | `ObjectId` / `ObjectCode`（SkuCode）/ `ObjectName` / `ObjectType` / `Status` |
| `fin_product_cost` | 产品成本主表 | `CostId` / `ObjectId` / `Version` / `MaterialCost` / `LaborCost` / `OverheadCost` / `TotalCost` / `EffectiveFrom` / `Status` |
| `fin_cost_component` | 成本项目明细 | `ComponentId` / `CostId` / `CostElement`（material/labor/overhead）/ `RefCode`（物料码/工序码）/ `Quantity` / `UnitPrice` / `Amount` |

幂等键：成本对象=`ObjectCode`；产品成本=`(ObjectId, Version)`；成本明细=`(CostId, CostElement, RefCode)`。

### 5.5 COGS 结转

销售出库确认收入时，同步结转成本（借 `6401` 主营业务成本 / 贷 `1405` 库存商品），金额 = 出库数量 × 产品标准成本，分录带 `ProductId` + `CustomerId` + `SalesRepId` 维度，使毛利可按任意维度分析。

本轮落地：郭志业 500 只盲盒按计划出库日 2027-01-21 结转（¥14.25 × 500 = ¥7,125）；李百诚两款各 100 只按 2026-12 结转。

---

## 6. 开发细节清单

### 6.1 数据库

| # | 变更 | 类型 | 说明 |
|---|---|---|---|
| 1 | `fin_voucher_entry` +5 列 +3 索引 | ALTER | 维度底座 |
| 2 | `fin_cost_object` | 新建 | 成本对象 |
| 3 | `fin_product_cost` | 新建 | 产品成本主表 |
| 4 | `fin_cost_component` | 新建 | 成本项目明细 |
| 5 | `fin_user_role` | 新建 | 本地角色镜像 |
| 6 | 存量库自愈 | 代码 | ALTER TABLE 幂等补列 |

### 6.2 后端

| # | 文件 | 改动 |
|---|---|---|
| 1 | `Entities.cs` | 5 个实体字段/新实体 |
| 2 | `FinDbContext.cs` | 映射、索引、decimal 精度 |
| 3 | `FinDbSeeder.cs` | 自愈 + 维度回填 + 成本种子 + 角色种子 |
| 4 | `VoucherService.cs` | `VoucherEntryInput` 扩展 5 个可选维度参数 |
| 5 | `ArService.cs` / `ApService.cs` | 凭证创建时写入维度 |
| 6 | `CostService.cs`（新） | 卷积计算、成本查询 |
| 7 | `CostController.cs`（新） | 成本对象/产品成本/明细/重算 |
| 8 | `BiService.cs`（新） | 三类角色看板聚合 |
| 9 | `BiController.cs`（新） | 4 个端点 |
| 10 | `FinPermissions.cs` | BI 权限码 + 角色映射 |
| 11 | `FinPermissionService.cs` | 本地角色接入 `GetLocalRolesAsync` |
| 12 | `AgingService.cs`（新） | AR/AP 账龄聚合 + 应付付款计划（Phase 1 补账龄） |
| 13 | `ArController.cs` / `ApController.cs` | `GET /api/ar/aging`、`GET /api/ap/aging`、`GET /api/ap/payment-plan` |
| 14 | `Program.cs` | 注册 `AgingService` |

### 6.3 前端

| # | 文件 | 改动 |
|---|---|---|
| 1 | `api/index.ts` | BI/成本接口与类型 |
| 2 | `views/bi/CeoDashboard.vue`（新） | 总裁看板 |
| 3 | `views/bi/SalesDashboard.vue`（新） | 业务员看板 |
| 4 | `views/bi/AccountantDashboard.vue`（新） | 会计看板 |
| 5 | `views/HomeView.vue` | 改为角色分发器 |
| 6 | `views/CostView.vue`（新） | 成本对象与产品成本 |
| 7 | `router` | `/bi/*`、`/cost` 路由 |
| 8 | `api/index.ts` | AR/AP 账龄与付款计划接口及类型（Phase 1 补账龄） |
| 9 | `views/ArApView.vue` | 新增"账龄分析"页签：应收/应付账龄分桶 + 逾期汇总 + 未结明细 + 应付付款计划 |

### 6.4 权限码

```
fin:bi:ceo        总裁看板
fin:bi:sales      业务员看板
fin:bi:accountant 会计看板
fin:cost:read     成本查询
fin:cost:manage   成本维护与重算
```

### 6.5 工作量

| 阶段 | 内容 | 工作量 |
|---|---|---|
| 维度底座 | 实体 + 自愈 + 写入点 + 回填 | M |
| 成本核算 | 3 表 + 卷积服务 + 种子 + COGS | L |
| 角色 BI | 3 看板 + 角色表 + 前端分流 | L |
| 测试与文档 | 测试 + vue-tsc + 文档 | M |
| **合计** | | **XL（约 2～3 周）** |

---

## 7. 分阶段路线

| 阶段 | 范围 | 目标 |
|---|---|---|
| **Phase 1（本轮）** | 维度底座、成本核算（产品标准成本 + COGS）、三类角色 BI、AR/AP 账龄与付款计划 | 总裁看得到经营全貌与真实毛利，业务员看得到自己的业绩，会计看得到待办、账龄与平衡 |
| Phase 2 | 固定资产（卡片/折旧/处置）、预算管理（编制/执行/对比） | 资产与预算闭环 |
| Phase 3 | 合并报表（组织抵销）、资金预测、坏账计提 | 集团层面合并与资金计划 |

---

## 8. 验收标准

1. 总裁看板可见收入、成本、毛利、毛利率、净利、现金、应收应付、渠道/产品/客户/业务员排行，数值与利润表一致
2. 业务员看板只能看到自己的数据（服务端强制过滤，越权访问返回空或 403）
3. 会计看板可见待过账、期间状态、试算平衡、待收待付、异常预警
4. 三款产品标准成本与本文档 5.3 节一致，且可追溯到 BOM 明细与工序工时
5. COGS 结转凭证借贷平衡，毛利可按客户/产品/业务员/渠道任意下钻
6. 存量库升级后不丢数据，自愈可重复执行；FIN 全量测试通过、前端 `vue-tsc` 与构建通过
7. 应收应付账龄按 0-30/31-60/61-90/90+ 分桶，分桶合计等于未结余额；closed/void 不计入；逾期按到期日单独统计；应付付款计划按到期剩余天数分桶，合计与未结余额一致

---

## 附：设计原则

- **单一真相源**：成本参数、维度 ID、角色定义全部进 `DemoCompanyProfile.cs`，不散落在各模块
- **幂等**：所有种子按业务键判重，服务重启不产生脏数据
- **口径唯一**：每个指标只有一个计算口径，写在服务层，前端不做二次计算
- **服务端鉴权**：角色数据范围在服务端强制过滤，不信任前端传参
- **向后兼容**：新增维度列可空、`VoucherEntryInput` 新参数可选，既有调用方零改动
