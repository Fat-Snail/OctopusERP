# 新增页面 / 菜单的权限门禁（强制）

> 适用范围：任何新增或修改的页面、菜单、路由、列表、详情、统计、导出、自动补全、
> 写接口、后台任务、AI 工具调用，以及任何新的角色授权。
>
> **只把菜单藏起来不算完成；只看 `[Authorize]` 不算完成；只加一个 `admin` 判断不算租户隔离。**
> 权限门禁未闭环时，禁止把任务标记为完成、禁止声称“权限已加”。

---

## 0. 先填“页面权限卡”

开始写代码前，必须在任务回复或 PR 描述里写出这张卡。角色、租户字段不明确时**先问用户**，
禁止默默选择“全部登录用户可看”或“只给 admin”。

```markdown
### 页面权限卡
- 系统 / 页面：
- 路由 path / 组件：
- UMC SystemCode / 菜单 path / 顺序：
- 页面查看权限码（给路由 meta.perm）：
- 操作权限码（create/update/delete/export/approve/...）：
- 授权角色（逐角色列，禁止用“全部用户”/“整个系统所有菜单”一笔带过）：
- 旧角色/旧用户如何调整：
- Tenant 字段与租户来源（只能来自服务端身份上下文）：
- 数据范围：all / 部门子树 / 本部门 / 仅本人 / 自定义；对应 UMC 范围：
- 敏感字段与脱敏：
- 读接口（列全：列表、详情、统计、导出、自动补全）：
- 写接口：
- 必加测试：
```

**禁止默认值**

- 新 `yiyi_sales`、`common`、`editor` 等业务角色**不自动获得**新页面权限；默认拒绝。
- 不能为了“方便测试”把新页面塞给所有已登录用户。
- `yiyi_admin` 是租户管理员，不是全局管理员；`admin` 才是全局通配。
- 不能按“整个系统全部菜单”给角色授权，必须按路径/权限码显式白名单：
  `Where(m => m.SystemCode == "xxx")` 这种批量授权是红线（历史上销售角色因此拿到全系统页面）。

---

## 1. UMC：菜单登记 + 现有角色授权

新增页面时，UMC 侧必须同步做以下几件事（当前仓库位置）：

1. 在 `OctopusUMC/src/OctopusUMC.Infrastructure/Persistence/BusinessMenuSeeder.cs`
   登记页面 C 菜单与 F 按钮权限；C 菜单的 `Permission` 填**页面访问权限码**，
   这样 `my-menus` 和 UMC token 的 `permission` claims 同源。
2. **存量库增量更新**：新增菜单不能只依赖首次全量 seed。
   `BusinessMenuSeeder.Seed` 里有“根节点存在就 skip”的逻辑；必须补幂等的
   `EnsureXxx`/增量菜单逻辑，保证已有数据库重启后也能拿到新菜单和权限码。
3. 在 `OctopusUMC/src/OctopusUMC.Infrastructure/Persistence/DbSeeder.cs`
   为现有用户/角色补授权。必须逐角色显式列出允许的 path/permission 白名单，
   同时移除旧的越界授权；不能只加不减。
4. 给角色新增页面时，写明对已有用户的影响：哪些角色能看到、哪些不能；
   新增角色要同时 seed 角色→用户关系。
5. 页面权限码必须能被以下两处同时读到：
   - `/my-menus`（包含给前端的 `permission` 字段）
   - `UserPermissionResolver` / token 的 `permission` claim
6. `OperationLog` 不能替代权限控制。

## 2. 前端：路由、侧边栏、按钮三层都要有

- 每条新 `route` **必须**有 `meta.perm`；没有 `meta.perm` 的新页面视为未完成。
- 侧边栏只认 UMC 返回的 `source === 'umc'` 菜单；UMC 明确返回空菜单时显示空，
  **绝不能回退成本地全量菜单**。
- `SubMenu.vue` 的 `localGroups` 每一项都必须带 `perm`；本地权限兜底按权限过滤，
  无法拉取权限时按空集 fail-closed。
- 操作按钮隐藏/禁用只能做体验优化，**不能作为安全边界**；后端接口必须单独拒绝。
- 用“直接输入 URL 会不会到无权限页”验证路由守卫，不要只验证菜单不显示。

## 3. 后端：页面权限 + 接口权限必须同源

- 新权限码在对应系统的 `XxxPermissions` 中定义常量，并在本地角色映射
  （如 `PlatformRoleMap`）或 UMC 角色菜单里授权；两处不能漏。
- 新读接口也必须挂 `[RequirePermission]`。当前仓库已不允许“读接口对所有登录用户开放”的旧口径。
- 每个写接口单独挂对应操作权限，不能拿查看权限代替写权限。
- 当前仓库所有业务系统 `appsettings.json` 的 `Octopus:PermissionSource` 为 `union`：
  UMC 菜单/按钮权限 claims 与本地岗位映射取并集，避免“菜单可见但接口无权限”。
- 仅本人可读的自助接口必须显式用服务端 `sub/UserId` 限定，不接受 query 里的
  `createdBy`/`userId`/`tenantId` 直接决定范围。
- 没有权限返回 403（或业务约定 404），不能返回 200 + 空数据当授权失败。

## 4. 数据权限与租户约束（不能只做菜单）

新增接口时，以下每一项都要检查，**多一个漏网接口就是数据泄漏**：

- [ ] 列表
- [ ] 详情（按 ID 直接访问）
- [ ] 统计 / 首页卡片 / 报表
- [ ] 导出 / 批量接口
- [ ] 自动补全 / 搜索建议 / 关联选择器
- [ ] 写操作前的对象归属校验（update/delete/approve）
- [ ] 后台任务 / Webhook / 消息 / AI 工具调用

规则：

1. 新增业务表要带租户归属字段（如 `TenantId`）；EF 查询加全局过滤或显式过滤。
   不能让 `TenantId` 只做前端传参。
2. 租户/数据范围只能从服务端身份上下文（JWT sub、UMC effective-policy、
   `scoped-user-ids` 等）计算，不能相信 query/body 传入的租户或负责人字段。
3. 数据范围判定必须覆盖主查询、`Include`/join、`Count`、聚合和导出；
   不能只过滤列表里的行。
4. 跨租户越权对象返回 404 语义（不暴露存在性），并确保写操作不会先改后查。
5. 缓存 key 必须包含 tenant/scope；后台任务与内部调用必须携带可验证的租户上下文。
6. UMC 数据范围/内部接口不可达时，租户管理员按 **fail-closed**（空范围）处理，
   不得回退全量。
7. 没有 `tenant_id`/租户归属的旧表，不能声称已租户隔离；需要迁移字段或写成明确例外。
8. 不能因为角色叫 `admin`、`yiyi_admin` 就绕过数据范围：
   全局 `admin` 才允许全量，`yiyi_admin` 走 UMC 数据范围。

## 5. 必须写的测试（缺一项不算完成）

- [ ] 未登录访问新接口 → 401
- [ ] 无该权限的普通用户/其他岗位 → 403；直接输 URL 也会被路由守卫拦截
- [ ] 有权限角色 → 200
- [ ] `GET /my-menus`：有无权限角色的菜单集合差异正确；UMC 返回空菜单时不显示全量本地菜单
- [ ] 角色授权断言：目标角色有该页面，非目标角色没有（至少覆盖 common/editor/销售/采购/MC/管理员）
- [ ] **读接口**（不只是写接口）的 403 测试
- [ ] 租户 A/B 同 ID 数据的列表、详情、写操作互不可见
- [ ] 统计/导出/自动补全等衍生接口不漏
- [ ] 篡改 query/body 的 tenantId / userId / createdBy 不能扩大范围
- [ ] UMC 不可达或范围解析失败 → fail-closed
- [ ] 受影响系统全量回归 + 前端 `npm run build`

测试说明必须是“菜单不显示 + 接口 403”两条都写，不能只凭前端截图。

## 6. 完成定义（Definition of Done）

提交前逐项勾选；未完成就如实写“未完成”，不要留下 TODO 后声称完成：

```markdown
- [ ] 页面权限卡已填写
- [ ] 新菜单/权限已进 BusinessMenuSeeder，存量库可幂等补齐
- [ ] 角色白名单已调整（含旧用户/旧角色纠偏）
- [ ] 路由有 meta.perm；无权限 URL → 403
- [ ] 侧边栏 UMC 为准，本地兜底也带 perm
- [ ] 新 GET/POST/PUT/DELETE 接口全部 RequirePermission
- [ ] 列表/详情/统计/导出/自动补全/写操作全部做数据范围与租户过滤
- [ ] 新表有租户字段，范围来自服务端身份而非请求参数
- [ ] 测试含 401/403/200、菜单差集、跨租户同 ID、读接口（不只是写）
- [ ] 全量回归 + 前端构建通过
```

## 7. 审查红线（出现任意一条即阻断）

- `[Authorize]` 或 `[HttpGet]` 后面没有 `[RequirePermission]` 的业务数据端点
- 新页面路由没有 `meta.perm`
- `SubMenu.vue` 里 `remoteNodes.length ? ... : localGroups` 或手动合并本地菜单
- `localGroups` 菜单项没有 `perm`
- `Where(m => m.SystemCode == "...")` 把整系统菜单批量授给角色
- `User.IsInRole("admin") || User.IsInRole("yiyi_admin")` 直接当数据范围全量
- 用前端传的 `tenantId` / `createdBy` / `ownerDeptId` 决定范围
- 只过滤列表，详情/统计/导出/自动补全仍全量
- 只有前端隐藏按钮，接口只有 `[Authorize]`

## 8. 本仓库快速定位点

| 层级 | 位置 |
|---|---|
| UMC 菜单登记/增量 | `OctopusUMC/src/OctopusUMC.Infrastructure/Persistence/BusinessMenuSeeder.cs` |
| UMC 角色/易尤账号授权 | `OctopusUMC/src/OctopusUMC.Infrastructure/Persistence/DbSeeder.cs` |
| UMC 菜单裁剪 | `OctopusUMC/src/OctopusUMC.Api/Services/MenuScopeService.cs` |
| UMC 权限 claims | `OctopusUMC/src/OctopusUMC.Api/Services/UserPermissionResolver.cs` |
| 前端路由权限 | 各 `web/*/src/router/index.ts` 的 `meta.perm` |
| 前端菜单来源/本地兜底 | 各 `web/*/src/components/app/SubMenu.vue` |
| 后端权限常量/角色映射 | 各 `src/*/Services/*PermissionService.cs` |
| 数据范围示例 | CRM `CustomerScopeService`、OMS `OmsPermissionService`、MES `WorkbenchController` |

**默认结论：新增页面没有完整权限门禁 = 没做完。**
