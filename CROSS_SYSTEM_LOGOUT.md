# 跨系统单点登出修复（UMS ↔ 各业务子系统）

> 2026-12-16。解决「用李四登录 UMC 后跳到子系统，子系统仍显示刚退出的 admin」。

## 1. 问题与根因

用户流程：admin 登录并访问子系统 → 退出 admin → 用李四登录 UMC → 跳子系统 → **子系统仍是 admin**。

根因有两层：

1. **前端会话不共享**：UMC（用户中心 5173）用 HttpOnly Cookie；各子系统（FIN/OMS/…）用 OIDC + `localStorage` 存 `oidc.user:*`。子系统路由守卫 `isLoggedIn()` 只读本地 token，有效期内不重新认证。UMC 退出/换账号时，子系统 localStorage 里的旧 admin token 完全不知道。
2. **登录态跨 origin 无法直接广播**：各子系统是 `localhost` 不同端口 = 不同 origin，`localStorage` / `BroadcastChannel` 都不能跨端口通信。

## 2. 方案：双通道

### 通道 A — 前端会话信号（即时）

**载体**：Cookie 按 host 不按端口，`localhost:5001` 写的 cookie 可被 `localhost:5173~5184` 的前端 JS 读到。

- UMC 登录成功 → 写 `umc_session_signal=<UserId>`；两个登出端点（`/api/account/logout`、`/connect/logout`）→ 写 `umc_session_signal=0`。
- 实现：`OctopusCommon/Security/CrossSystemSessionSignal.cs`（非 HttpOnly、Path=/、SameSite=Lax、值仅 UserId 非凭据）。
- 各子系统 `oidcService.ts` 在 `getUser()`/`isLoggedIn()` 读到 token 时比对 `umc_session_signal` 与 token.sub：不符（换账号）或为 `0`（已退出）→ 清本地 `oidc.user:*`、返回未登录、路由守卫跳 `/login`。
- 覆盖 11 个基于 UMC OIDC 的前端（FIN/OMS/WMS/MES/PLM/CRM/HRM/OA-Web/OA-H5/客户门户/供应商门户）。
- **Retail 不适用**：它走独立 Keycloak（`localhost:8088/realms/octopus`），设计上「只信任 token、不回查 UMC」，故不改。

### 通道 B — Back-channel 撤销（服务端权威）

即使有人绕过前端、直接拿旧 access_token 调 API，也要拒绝。

- UMC 退出时 `LogoutNotifier`：
  1. 用 `IOpenIddictTokenManager` 撤销该用户全部 OIDC token（含 refresh token），从根源断绝续期；
  2. 用共享密钥 `UmcNotify:SharedSecret`（兼容 `Notify:SharedSecret`）HMAC-SHA256 签 `(sub, logoutAt)`，并发 POST 到 8 个后端 `/api/internal/back-channel-logout`。
- 各后端接收端点验签后，把「该 sub 的登出时间」写入 `IDistributedCache`（Redis 生产 / 内存开发）。
- `BackChannelTokenValidator`（`IPostConfigureOptions<JwtBearerOptions>`）包装各后端既有 JWT 事件，`OnTokenValidated` 时比对 `token.iat` 与登出时间：早于登出时间（留 60s 时钟偏移）→ 拒绝。新登录令牌放行。
- 安全：生产漏配密钥 fail-closed；HMAC 恒定时间比较；缓存/解析失败放行（主认证仍由签名保证，本层是额外防护）。

**配置项**：`UmcNotify:SharedSecret`（开发默认 `umc-notify-secret-dev`）。UMC 与 8 个后端需一致。

## 3. 改动文件

- 共享：`OctopusCommon/Security/CrossSystemSessionSignal.cs`、`BackChannelLogout.cs`、`BackChannelTokenValidator.cs`；`OctopusCommon.csproj` 增 JwtBearer 包引用
- UMC：AccountController、AuthorizationController（写信号 + 触发 LogoutNotifier）、Program.cs（注册）、新 `Services/LogoutNotifier.cs`
- 8 后端：各加 `BackChannelLogoutController.cs`（OA/PLM 是**在原 Keycloak backchannel 端点上追加新方法**，未覆盖）、Program.cs 注册 PostConfigure；FIN/PLM/HRM/OMS 补 appsettings 密钥
- 11 前端：`oidcService.ts` 注入 `umcSessionMatches()` 校验
- 测试：`BackChannelLogoutTests`（UMC，签名/撤销/令牌判定）、`BackChannelLogoutEndpointTests`（FIN 端点集成）

## 4. 验证

- UMC 329/329、FIN 100/100、OMS 110、WMS 495、CRM 82、MES 169、PLM 72、OA 160、HRM 41 全绿
- 11 个前端 `vue-tsc --noEmit` 通过；FIN `npm run build` 通过
- OA 原 `BackchannelLogout_Returns200` 曾因脚本误覆盖原文件而 404，已恢复原端点并追加新方法共存，160/160 通过

## 5. 生效方式

重启 **UMC + 8 个业务后端**；前端重新构建/部署后刷新页面。登录 UMC → 跳子系统时，若 UMC 身份与子系统本地 token 不符，子系统会自动清会话并跳登录页，用户点登录即静默重新授权拿到当前账号的 token。
