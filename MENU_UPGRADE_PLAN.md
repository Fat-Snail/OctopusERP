# 业务系统菜单升级方案（菜单与权限码统一由 UMC 配置）

> 起因（2026-12-10）：用户询问「`my-perms` 是什么、怎么配」，随后要求
> 「新增菜单如何处理」，最终目标是 **业务系统的菜单与权限码可以在 UMC 界面配置**，
> 不再散落在 8 个系统的前端硬编码数组与后端静态映射表里。
>
> 前置：已完成的三步权限闭环（行级数据权限 → 字段级脱敏 → 跨系统策略分发），
> 见 `.workbuddy/memory/2026-12-10.md`。本文只处理 **菜单与功能权限**，不重复数据权限。

---

## 0. 扫描结论（现状）

### 0.1 两套完全不同的菜单机制

| | UMC 自身 | 8 个业务系统 |
|---|---|---|
| 菜单存储 | 数据库 `sys_menu` | **前端硬编码** `SubMenu.vue` 的 `groups` 数组 |
| 权限码 | 数据库 `Menu.Permission` | **后端硬编码** `XxxPermissions.PlatformRoleMap` |
| 角色→权限 | `RoleMenu` 表（界面可配） | 静态字典（改代码才生效） |
| 下发接口 | `GET /api/system/menu/my-routes` | `GET /api/{sys}/my-perms`（只返回权限码，**不返回菜单**） |
| 新增菜单 | 界面点「新增」 | 改 `SubMenu.vue` + `router/index.ts` + 建组件 |
| 缓存 | `IDistributedCache` + 版本号失效 | 前端 pinia store（每会话一次） |

**根因**：业务系统只有「权限码清单」，没有「菜单清单」这一层。菜单是前端写死的，
所以 UMC 无从配置——它连菜单有哪些都不知道。

### 0.2 各系统菜单与权限码规模

| 系统 | 菜单分组 | 菜单项 | 路由数 | 权限码 | 菜单带 `perm` 标注 | 路由守卫 |
|---|---|---|---|---|---|---|
| WMS | 10 | 37 | 41 | 18 | 0 | 无 |
| OA | 5 | 22 | 41 | 13 | 9 | 无 |
| MES | 3 | 9 | 13 | 7 | 0 | 无 |
| OMS | 3 | 8 | 12 | 8 | 0 | 无 |
| PLM | 6 | 8 | 17 | 9 | 0 | 无 |
| FIN | 4 | 6 | 10 | 19 | 5 | **有**（`meta.perm`） |
| CRM | 3 | 6 | 10 | 5 | 0 | 无 |
| HRM | 3 | 4 | 8 | 4 | 0 | 无 |
| **合计** | **37** | **100** | **152** | **83** | **14** | — |

关键观察：

- **只有 FIN 和 OA 的菜单按权限隐藏**，其余 6 个系统菜单全显示、只控写按钮。
  这是刻意设计（读端点对全员开放），但也意味着「配了菜单权限也看不出效果」。
- **FIN 是唯一有路由守卫的**：直接输 URL 也进不去未授权页面。
- 权限码命名已统一为 `{sys}:{模块}:{动作}`，具备迁移条件。

### 0.3 现有能力可复用的部分

| 能力 | 位置 | 可复用性 |
|---|---|---|
| 菜单树构建 + 空目录剪枝 + 父节点补全 | `MenuController.GetMyRoutes` | 直接复用 |
| 角色→菜单授权 + 缓存版本失效 | `RoleController.BindMenu` / `MenuCacheInvalidator` | 直接复用 |
| 内部密钥鉴权（fail-closed） | `InternalApiSecret.Resolve` | 直接复用 |
| 跨系统共享客户端（3s 超时 + 失败降级 + 状态登记） | `OctopusCommon/Services/UmcUserService` | 参照新建 |
| 策略缓存（5 分钟、失败不缓存） | WMS `UmcPolicyCache` | 参照新建 |
| 列级自愈（免 EF Migrations） | ADR-007 | 扩字段时复用 |

---

## 1. 设计原则

1. **UMC 是菜单与权限码的唯一事实源**，业务系统不再各自维护。
2. **菜单可见性 ≠ 安全边界**。菜单只决定「看不看得见」，真正的拦截仍在各系统
   `[RequirePermission]`。UMC 配错菜单不会造成越权，只会让人看不到入口。
3. **权限码语义不变**。仍用现有 `{sys}:{模块}:{动作}`，不重新发明命名，
   迁移时后端 `[RequirePermission]` 一行都不用改。
4. **迁移期双轨**：本地 `PlatformRoleMap` 保留为兜底，UMC 下发失败时按本地映射解析，
   避免 UMC 抖动导致全员锁死（fail-open 到旧行为，而不是 fail-closed 到无权限）。
5. **分批推进**，每批可独立上线、可回滚。WMS 单系统试点后再铺开。

---

## 2. P0 — UMC 侧：菜单模型支持多系统

### 2.1 扩展 `Menu` 实体

现有 `Menu` 无「属于哪个系统」的概念，8 个系统的菜单塞进一张表必须能区分。

```csharp
public class Menu
{
    // ... 现有字段不变
    /// <summary>所属系统：umc/wms/mes/oms/plm/fin/crm/hrm/oa</summary>
    public string SystemCode { get; set; } = "umc";
}
```

用 ADR-007 列级自愈加列，不引入 EF Migrations。

### 2.2 ID 段规划（避免与现有 UMC 菜单冲突）

现有 UMC 占用 `1–125`、`1001–1044`。业务系统分配独立段：

| 系统 | 目录段 | 菜单段 | 按钮段 |
|---|---|---|---|
| WMS | 20000–20999 | 21000–21999 | 22000–22999 |
| OA | 30000–30999 | 31000–31999 | 32000–32999 |
| MES | 40000–40999 | 41000–41999 | 42000–42999 |
| OMS | 50000–50999 | 51000–51999 | 52000–52999 |
| PLM | 60000–60999 | 61000–61999 | 62000–62999 |
| FIN | 70000–70999 | 71000–71999 | 72000–72999 |
| CRM | 80000–80999 | 81000–81999 | 82000–82999 |
| HRM | 90000–90999 | 91000–91999 | 92000–92999 |

### 2.3 菜单管理界面按系统筛选

`views/system/menu/index.vue` 增加「所属系统」下拉与列；`my-routes` 增加
`?system=` 参数（UMC 自己的前端仍传 `umc`，行为不变）。

### 2.4 权限码从菜单表派生

`AccountController` 登录时已在收集 `Menu.Permission` 写入 `permission` claim，
逻辑不变——业务系统权限码登记为 `F` 类型菜单后，**自动进入 JWT**，
各系统 `SensitiveFieldPolicy` 与 `my-perms` 无需改动即可读到。

### 2.5 种子：把 8 个系统现有菜单与权限码搬进 UMC

一次性幂等 Seeder，把第 0.2 节的 100 个菜单项 + 83 个权限码按现有结构写入。
菜单的 `path`/`component` 取自各系统 `router/index.ts`，权限码取自
`XxxPermissions` 常量。**只搬数据，不改任何系统行为**。

---

## 3. P1 — WMS 试点：菜单改为 UMC 下发

### 3.1 共享客户端

`OctopusCommon/Services/UmcMenuService.cs`（参照 `UmcUserService`）：

```csharp
Task<List<UmcMenuDto>?> GetMyMenusAsync(string systemCode, long userId, CancellationToken ct);
```

- `X-Internal-Secret` 鉴权，3 秒超时；
- 失败返回 `null` 并登记 `CrossSystemStatus`，调用方降级；
- 单例缓存 5 分钟，失败不缓存。

### 3.2 UMC 内部端点

```http
POST /api/internal/menus/my-menus
X-Internal-Secret: <secret>
{ "systemCode": "wms", "userId": 12 }
```

返回该用户在该系统可见的菜单树（复用 `GetMyRoutes` 的父节点补全与空目录剪枝）。

### 3.3 WMS 侧

- 新增 `GET /api/wms/my-menus`：调共享客户端，失败时回退本地静态清单并标注 `source: "local"`；
- `SubMenu.vue` 改为消费该接口，删除硬编码 `groups` 数组（保留为降级兜底常量）；
- 菜单项与权限码的对应关系由 UMC 决定，前端不再判断。

### 3.4 验收

- admin 看到全部 37 项；editor 看到作业类、看不到配置类；
- UMC 停掉时 WMS 仍能用本地兜底菜单进入（不锁死）；
- 菜单新增/隐藏改 UMC 配置即可生效，无需发版。

---

## 4. P2 — 铺开其余 7 个系统

按「菜单带 perm 标注数」从小到大、风险从低到高：

| 批次 | 系统 | 理由 |
|---|---|---|
| P2-1 | FIN | 已有菜单 `perm` + 路由守卫，改造最接近终点 |
| P2-2 | OA | 已有菜单 `perm` + 本地角色表，需处理双角色源合并 |
| P2-3 | HRM / CRM | 菜单项少（4/6），权限码少（4/5） |
| P2-4 | MES / OMS / PLM | 菜单项中等，需先决定是否给读端点加权限 |

每批同一套动作：登记菜单到 UMC → 后端加 `my-menus` → 前端改动态渲染 → 保留本地兜底。

### 4.1 OA 的特殊性

OA 有本地角色表（`oa_sync_user.OaRoles`：`oa_admin` / `oa_manager` / `oa_user`），
是 8 个系统里唯一「角色可界面配置」的。合并策略：

- 平台角色（UMC）→ UMC 菜单授权；
- OA 本地角色 → 继续走 `OaPermissions.RolePermissions`；
- 两者取并集（与现有 `Resolve` 口径一致），不改成取交集。

---

## 5. P3 — 收口：权限码也由 UMC 授权

P0–P2 完成后，`PlatformRoleMap` 仍决定「角色能干什么」。P3 把它也交给 UMC：

- 角色在 UMC 勾选业务权限码（`F` 类型菜单）；
- 各系统 `SystemPermissionService` 增加一条解析分支：先读 JWT 的 `permission` claim
  （UMC 授权），再并上本地 `PlatformRoleMap`（兼容期兜底）；
- 稳定一个版本后删除本地映射表，`XxxPermissions` 只保留常量定义。

这一步风险最高（会改变现有角色能做什么），必须放在最后，且要能一键回退。

---

## 6. 明确不做的事

- **不把业务权限码塞进 UMC 现有 `sys_menu` 的 UMC 段**：用 `SystemCode` 隔离，
  UMC 自己的菜单管理界面默认只看 `umc`。
- **不引入 ABAC / 数据库 RLS**：现有「角色数据范围 + 服务端裁剪」够用，
  复杂度上升换不来当前阶段的收益。
- **不改造数据权限与字段权限**：那两层已完成，本方案不动。
- **不做菜单级数据权限**：菜单只管可见性，行级过滤仍由 `DataScopeService` 负责。

---

## 7. 风险与回退

| 风险 | 影响 | 缓解 |
|---|---|---|
| UMC 不可达 | 全系统菜单拉不到 | 本地静态兜底 + `source` 标注，不 fail-closed |
| 菜单配错导致入口消失 | 用户以为功能没了 | 菜单可见性不影响接口权限；`[RequirePermission]` 仍拦 |
| 权限码迁移漏项 | 某个写接口突然 403 | P3 才动权限判定；P0–P2 只动菜单可见性 |
| ID 段冲突 | 菜单树错乱 | 独立段 + Seeder 幂等校验 |
| 双轨期口径漂移 | UMC 与本地不一致 | 加一个对账脚本，列出 UMC 授权与本地映射的差异 |

每批回退方式：前端切回本地常量、后端 `my-menus` 返回 `source: "local"`，
均无需回滚数据库。

---

## 8. 实施顺序

1. **P0**（UMC 侧，1 个系统改动）：扩 `Menu.SystemCode` → 菜单管理界面加系统筛选
   → `my-routes` 加 `?system=` → Seeder 搬入 100 菜单 + 83 权限码。
2. **P1**（WMS 试点）：共享客户端 → UMC 内部端点 → WMS `my-menus` → 前端动态渲染。
3. **P2**（7 系统铺开）：FIN → OA → HRM/CRM → MES/OMS/PLM。
4. **P3**（权限码收口）：`permission` claim 优先 → 删本地映射表。

P0 与 P1 之间可停顿验证；P2 每批独立提交；P3 需单独评审。

---

## 9. 实施记录（2026-12-10）

### P0 已完成：`0485d6e`（与 P1 合并提交）
- `Menu.SystemCode` 落库，ADR-007 自愈补列；`my-routes` / `tree` / `list` 支持 `?system=`，未传时保持历史缓存键。
- 新增 `MenuScopeService`：浏览器 `my-routes` 与内部端点共用裁剪逻辑。
- `BusinessMenuSeeder` 幂等登记 8 个系统菜单与权限码；admin 获得全部授权，其它角色留空待配。
- 角色绑定改为按 `systemCode` 局部替换，并拒绝跨系统菜单 ID——这是关键修复，
  否则管理员配完 WMS 会把 UMC 自己的菜单授权清掉。
- 菜单管理页、角色授权弹窗增加系统切换；勾选状态用全量 ID 保留。

### P1 已完成：`0485d6e`
- `OctopusCommon` 新增 `UmcMenuService`（X-Internal-Secret、3s 超时、失败登记状态）
  与 `UmcMenuCache`（5 分钟、失败不缓存）。
- UMC 新增 `POST /api/internal/menus/my-menus`。
- WMS `GET /api/wms/my-menus`：UMC 优先，失败回退本地；前端 SubMenu 动态渲染 + 本地兜底。

### P2 已完成：`a3b4016`
- 其余 7 个系统同样接入；FIN/OA 保留原有 perm 二次门禁（OA 还回填 badge）。
- 各系统本地 `groups` 全部保留为降级兜底。

### 验证
- UMC 303 / WMS 265 / FIN 75 / OA 160 / HRM 41 / CRM 73 / MES 159 / OMS 100 / PLM 68 测试全绿。
- 9 个前端 `vue-tsc` 0 错误；所有 API 编译 0 错误；lock、P18/MySQL 未触碰。

### P3 已完成（收口第一阶段）：权限码可经 UMC 配置，默认仍走本地
三个前置缺口已全部补齐，且**默认行为不变**（各系统仍是 local 模式）：

1. **Token 下发 permission claim**：新增 `UserPermissionResolver`，让
   AccountController（登录/刷新）与 AuthorizationController（OIDC 授权/令牌）
   共用一套权限解析。授权端点把 `permission` 写进 access_token（不进 identity_token），
   令牌端点刷新时按当前 UMC 授权重算。`SensitiveFieldPolicy` 从此拿到真实 claim。
2. **权限迁移**：新增 SQL 迁移 `20261210_001_business_editor_permissions.sql`，
   把 6 个系统 editor 的现有 `PlatformRoleMap`（WMS 13 / FIN 11 / MES 4 / OMS 4 /
   CRM 4 / PLM 8，共 44 项）授权给平台 editor。用 RoleKey + SystemCode + Permission
   匹配（不依赖动态 MenuId），`NOT EXISTS` 幂等，不删除 20261207 建立的 UMC 菜单授权。
3. **回退开关**：`OctopusCommon/Security/SystemPermissionService` 读取
   `Octopus:PermissionSource`：`local`（默认）/ `umc` / `union`。
   - `local`：完全沿用本地 `PlatformRoleMap`，与 P2 行为一致；
   - `union`：本地映射 ∪ UMC claim（灰度推荐）；
   - `umc`：只用 UMC claim。
   - admin 恒通配，未知值一律 fail-safe 回 local。读不到配置（单测直接 new）也按 local。

**如何启用**（默认关闭，需显式配置）：
```json
{ "Octopus": { "PermissionSource": "union" } }
```
先在所有系统切 `union` 观察一个版本——此时 UMC 角色界面勾选的业务权限码
会并入现有权限，撤销则只影响 UMC 部分（本地映射仍在，不会失权）。
确认稳定后再逐个切 `umc`，最后才能删除各系统本地 `PlatformRoleMap`。

**仍未做**：删除本地映射表（`XxxPermissions.PlatformRoleMap`）。这是 P3 第二阶段，
必须等 `umc` 模式在生产稳定运行一个版本后再动，且与本阶段可独立回退。

**回归修复**：`2f71741` —— P0 新增 `SystemCode` 时 SQLite 自愈把历史菜单填成
空串，导致超管侧边栏全空；已回填 + 查询层兼容 + 启动清缓存。

---

## 10. 验收标准

- 在 UMC 菜单管理界面能看到 8 个系统的菜单，且可按系统筛选；
- 给某角色勾选/取消某个业务菜单后，对应系统侧边栏立即变化，无需发版；
- UMC 停机时各系统仍可登录并看到本地兜底菜单；
- 越权调用接口仍返回 403（菜单隐藏不代替后端拦截）；
- 各系统测试套件全绿，`vue-tsc` 0 错误；
- 8 个坏 lock、P18/MySQL 未触碰。
