# CRM 客户治理方案（第一版）

> 日期：2026-12-17  
> 背景参考：[DeepSeek 分享对话](https://chat.deepseek.com/share/8ach4mbjg80in1vly5)——客户不是全员无差别可见；需用「线索/潜客/成交/公海」区分阶段，用查重与冲突提示解决“客户是否已被同事跟进”，用保护期与有效跟进管理归属，基础信息可查重但联系方式、跟进记录仅限负责人及上级。  
> 本文对应需求文档 YE-25（正规 CRM 客户治理）与 YE-26（李四客户梳理）。

---

## 1. 现状与问题

当前 `OctopusCRM` 的客户能力：

- `crm_customer` 有 `CustomerType`（customer/agent/franchisee）、`SourceChannel`、`BusinessModel`、`Level`、`Status`，**没有负责人、归属部门、生命周期阶段、隐私级别、保护期**。
- `CustomerService.GetListAsync` / `GetByIdAsync` / `GetContacts` 对任何登录用户返回全量客户与**明文手机号/邮箱**。
- `CustomerController` 写操作只校验 `crm:customer:manage` 权限码；李四具备 editor → 可改/删任何客户。
- 联系人无查看留痕，跟进无系统记录；保护期与公海回收无从谈起。

由此产生用户提出的三个问题：

| # | 问题 | 现状表现 |
|---|---|---|
| 1 | **归属问题** | 客户无 Owner，无法判断是谁的客户；任何人都能改、删、跟进 |
| 2 | **私下联系** | 明文联系方式随意浏览，联系过程无系统记录，无法判定“有效跟进” |
| 3 | **客户隐私** | 联系人电话/邮箱、地址、备注全员可见，越权无拦截、无审计 |

---

## 2. 治理模型（第一版取舍）

### 2.1 三层分类（互不替代）

1. **业务类型 `CustomerType`**（已有）：customer / agent / franchisee。
2. **生命周期 `LifecycleStage`**（新增）：`lead`（线索）→ `prospect`（潜客）→ `qualified`（已确认意向）→ `won`（成交）→ `pool`（公海）。  
   线索仍保留在 `crm_lead`，转化后才进入客户档案；客户档案用 `LifecycleStage` 标识阶段。
3. **归属 `OwnershipType` + `OwnerUserId`**（新增）：
   - `private`：专属客户，有明确负责人，他人不可浏览；
   - `company`：公司客户，基础信息全员可见（查重用），详情仍受控；
   - `pool`：公海客户，`OwnerUserId = null`，可按规则领取。

### 2.2 可见性矩阵

| 角色 | 客户列表 | 客户详情 | 联系方式 | 写操作 |
|---|---|---|---|---|
| admin / yiyi_admin | 全部 | 全部 | 明文 | 全部 |
| 负责人本人 | 本人专属 + 公海 + 公司客户 | 本人/公海/公司 | **默认脱敏，显式查看后留痕** | 本人客户 |
| 其他业务员 | 看不到他人 private；公海/公司仅基础字段 | 他人 private 返回 404 | 不提供 | 404 |

> 关键：不是“全员可见客户名单”，而是“**查重可见**”。销售通过 `/api/customer/duplicate-check` 用名称或手机号查重，只返回客户编码、名称、状态、负责人/归属部门（证明“已有主”），不返回电话、邮箱、地址、跟进记录。

### 2.3 防私下联系与审计

- 任何角色（含负责人）默认看到的手机号/邮箱均为脱敏串；明文只能经 `POST /api/customer/{id}/contacts/{contactId}/reveal?reason=...` 获取，理由必填。
- 每次查看明文写入 `crm_customer_access_log`（谁、何时、哪个客户、什么动作、理由）。管理员可查审计日志。
- 联系客户必须在系统留痕：`POST /api/customer/{id}/follow-ups` 记录渠道、沟通内容、下一步、联系时间；只有留痕的跟进才更新 `LastFollowUpAt`（有效跟进），用于保护期判断。
- 公海客户领取后进入保护期；到期且无有效跟进自动回池，防止长期占位。

### 2.4 保护期（按业务类型，可配置）

| 客户类型 | 保护期 | 依据 |
|---|---|---|
| customer（零售/快消） | 30 天 | 决策周期短 |
| franchisee（加盟） | 60 天 | 决策链中等 |
| agent（代理/项目） | 90 天 | 采购周期长 |

常量放 `DemoCompanyProfile.CustomerProtectionDays`。回收规则：`ProtectionUntil < now` 且 `LastFollowUpAt < ProtectionUntil` → 自动回池；有有效跟进则不回收，由负责人继续跟进或申请延期（第一版不做审批流）。

---

## 3. 数据与接口改动

### 3.1 `crm_customer` 新增列

| 列 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `OwnerUserId` | INTEGER NULL | NULL | 负责人 UMC userId；NULL=公海 |
| `OwnerDeptId` | INTEGER NULL | NULL | 归属部门（易潮玩渠道经销部=507） |
| `OwnershipType` | TEXT NULL | private | private/company/pool |
| `LifecycleStage` | TEXT NULL | prospect | lead/prospect/qualified/won/pool |
| `PrivacyLevel` | TEXT NULL | normal | normal/restricted（restricted=他人禁看联系方式） |
| `ProtectionUntil` | TEXT NULL | NULL | 保护期截止 |
| `LastFollowUpAt` | TEXT NULL | NULL | 最近一次系统留痕跟进时间 |

存量库由 `EnsurePortalSchema` 列级自愈（`ALTER TABLE`），新库由 `EnsureCreated` 建全列。

### 3.2 新表

- `crm_customer_access_log`：Id / CustomerId / UserId / UserName / Action / Reason / Detail / CreatedAt。
- `crm_customer_follow_up`：FollowUpId / CustomerId / OwnerUserId / Channel / Content / NextAction / ContactedAt / CreatedBy / CreatedAt。

### 3.3 契约（`OctopusCommon/Seeding/DemoCompanyProfile.cs`）

新增常量类 `CustomerOwnershipTypes`、`CustomerLifecycleStages`、`CustomerPrivacyLevels`、`CustomerProtectionDays`；新增 `SalesRepLiSiDeptId=507`；新增 `LiSiCustomerGovernance`（客户编码 → 生命周期/隐私/保护期）。

### 3.4 接口

| 方法 | 路径 | 说明 |
|---|---|---|
| GET | `/api/customer?scope=mine\|pool\|all&stage=` | 服务端强制范围，前端参数不能越权 |
| GET | `/api/customer/{id}` | 返回 DTO；非负责人 private → 404；联系方式默认脱敏 |
| POST | `/api/customer/duplicate-check` | 名称/手机号查重，返回“已有主”提示，无隐私字段 |
| POST | `/api/customer/{id}/claim` | 领取公海客户，写 Owner 与保护期 |
| POST | `/api/customer/{id}/release` | 负责人/管理员退回公海 |
| POST | `/api/customer/{id}/contacts/{contactId}/reveal` | 查看明文联系方式（理由必填，留痕） |
| GET/POST | `/api/customer/{id}/follow-ups` | 跟进留痕列表 / 新增（更新有效跟进时间） |
| GET | `/api/customer/{id}/access-logs` | 仅管理员，合规审计 |
| GET | `/api/customer/follow-up-log` | 仅集团账号（admin / yiyi_admin），跨客户跟进日志，按负责人/客户/时间/关键字筛选 |

写操作统一：非负责人或公海客户 → 404；admin 全量。

---

## 4. 李四客户梳理（YE-26）

| 客户编码 | 客户 | 业务类型 | 生命周期 | 归属 | 隐私 | 保护期 | 说明 |
|---|---|---|---|---|---|---|---|
| CUS-LS-001 | 淘乐乐淘宝店铺（郭志业） | customer | won（成交） | 李四专属 | restricted | 30 天 | 定制盲盒合同 500 只、定金 3 万 |
| CUS-LS-002 | 天使美贸易公司（林美轩） | franchisee | qualified（潜客） | 李四专属 | restricted | 60 天 | 儿童玩具定制询盘，未成交 |
| CUS-LS-003 | 福州天成超市（李百诚） | customer | won（成交） | 李四专属 | restricted | 30 天 | 童趣系列月度订购 + 每月 23 日缺货提醒，A 级重点 |

其余客户：

- `CUS-EY-001~006`（直营/代理/加盟六类）：初始化为**公海**，生命周期 `pool`，任何销售可查重、可领取；领取后按业务类型进入保护期。
- `CUS-20260101-*` 示例客户与 `CUS-GARM-*` 服装客户：初始化为**公海**，详情脱敏；示例客户中已绑门户账号的两条保留门户隔离。
- `LED-EY-*` 线索：仍在 `crm_lead`，不进入客户列表；转化时才生成客户档案。

> 幂等：补种/回填只写 `OwnershipType == null` 的存量行，不覆盖用户后续调整；李四三客户按 `CustomerCode` 精确回填归属。

---

## 5. 实施顺序与验收

1. 契约 + 实体 + DbContext + 存量自愈 + seeder 回填；
2. `CustomerScopeService`（admin 判定、范围、脱敏）与 `CustomerService` 新接口；
3. Controller 收紧 + 新端点；
4. 前端客户列表归属/阶段筛选、领取、脱敏查看留痕、跟进入口；
5. 测试：范围隔离、脱敏与留痕、查重不泄密、领取/回收、李四客户治理字段；
6. 文档回填 commit 号。

**验收标准**

- 李四登录 CRM 客户列表：只看本人 3 家专属客户 + 公海客户；看不到其他 private 客户。
- 用另一个非管理员账号：对李四客户详情/联系方式/编辑/删除全部 404；查重只能看到“已被李四（渠道经销部）跟进”。
- 联系人电话默认 `130****9432`；点“查看”填理由后返回明文，管理员审计日志可见。
- 公海客户领取后 `OwnerUserId` 变为当前用户、生成保护期；退回公海后他人可领取。
- 李四三客户在列表中显示归属=专属、生命周期=成交/潜客、隐私=受限。

---

## 6. 已知边界（第一版不做）

- 不做客户转移审批流、公海管理员角色、持有上限校验、原负责人冷却期；预留字段，后续按实际规则加。
- 不做字段级加密与数据库审计日志外发；第一版只做 API 层脱敏 + 应用审计表。
- 不做跨系统（OMS/FIN）客户可见性联动；本次只改 CRM。
