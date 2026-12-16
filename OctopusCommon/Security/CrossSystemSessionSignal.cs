using Microsoft.AspNetCore.Http;

namespace OctopusCommon.Security;

/// <summary>
/// 跨系统单点会话信号（解决「UMC 退出/换账号后，子系统仍显示旧账号」）。
///
/// 背景：各子系统是 localhost 不同端口 = 不同 origin，localStorage/BroadcastChannel
/// 都无法跨端口通信；但 Cookie 按 host（不按 port）存储，localhost:5001 写的 cookie
/// 可被 localhost:5173~5184 的所有前端 JS 读到。因此用一个 JS 可读的信号 cookie
/// 作为「当前 UMC 登录身份」的共享真相源：
/// - UMC 登录成功 → 写当前 UserId；
/// - UMC 退出（/api/account/logout 或 /connect/logout）→ 写 "0"；
/// - 子系统 oidcService 在读本地 token 时比对 signal 与 token.sub，不一致即清本地会话。
///
/// 本 cookie 只携带 UserId（非敏感），不承载认证；真正的认证仍是各系统的 HttpOnly
/// Cookie / OIDC token。即使攻击者伪造该 cookie，也只会让自己被登出，不会提权。
/// </summary>
public static class CrossSystemSessionSignal
{
    /// <summary>前后端约定的 signal cookie 名（前端 oidcService 用同名字面量）。</summary>
    public const string CookieName = "umc_session_signal";

    /// <summary>退出/无会话时的哨兵值。</summary>
    public const string SignedOut = "0";

    /// <summary>写入当前登录用户（登录成功时调用）。</summary>
    public static void Write(HttpResponse response, long userId) =>
        WriteValue(response, userId.ToString());

    /// <summary>写入退出哨兵（两个登出端点调用）。</summary>
    public static void WriteSignedOut(HttpResponse response) =>
        WriteValue(response, SignedOut);

    private static void WriteValue(HttpResponse response, string value)
    {
        // 不设 Domain：host-only cookie，浏览器按 host 共享给同机所有端口；
        // HttpOnly=false：子系统前端 JS 需要读取（值仅为 UserId，非认证凭据）；
        // SameSite=Lax：同站各端口请求默认携带；开发环境 HTTP 故 Secure=false。
        response.Cookies.Append(CookieName, value, new CookieOptions
        {
            Path = "/",
            HttpOnly = false,
            Secure = false,
            SameSite = SameSiteMode.Lax,
            Expires = DateTimeOffset.UtcNow.AddDays(7),
        });
    }
}
