using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using System.Security.Claims;

namespace OctopusCommon.Security;

/// <summary>
/// 把 UMC OIDC access_token 里的 <c>role</c> claim 同步成 <see cref="ClaimTypes.Role"/>。
///
/// 背景：UMC 用 OpenIddict 下发标准 OIDC claim <c>role</c>（见 AuthorizationController），
/// 各子系统 JwtBearer 均设置 <c>MapInboundClaims = false</c>，于是 JWT 里的 <c>role</c>
/// 不会被映射成 <see cref="ClaimTypes.Role"/>。<c>RequireRole(...)</c> 内部走
/// <c>ClaimsPrincipal.IsInRole()</c>，默认只读 <see cref="ClaimTypes.Role"/> —— 结果
/// 真实登录后所有命名策略一律 403，而 my-perms 因为同时读两种 claim 又能正常放行，
/// 出现「菜单看得到、前端放行、接口 403」的错位。
///
/// 这里在令牌校验后把 <c>role</c> 复制一份为 <see cref="ClaimTypes.Role"/>：
/// - 真实 JWT 只有 <c>role</c> → 复制后 IsInRole 生效；
/// - 测试工厂手工塞 <see cref="ClaimTypes.Role"/> → 原样保留，既有用例不受影响；
/// - 两种 claim 同时存在时不重复添加。
///
/// 注册：<c>builder.Services.AddSingleton&lt;IPostConfigureOptions&lt;JwtBearerOptions&gt;, RoleClaimNormalizer&gt;()</c>
/// </summary>
public sealed class RoleClaimNormalizer : IPostConfigureOptions<JwtBearerOptions>
{
    public void PostConfigure(string? name, JwtBearerOptions options)
    {
        var prior = options.Events;
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = prior?.OnMessageReceived,
            OnAuthenticationFailed = prior?.OnAuthenticationFailed,
            OnChallenge = prior?.OnChallenge,
            OnForbidden = prior?.OnForbidden,
            OnTokenValidated = async ctx =>
            {
                if (prior?.OnTokenValidated is not null)
                    await prior.OnTokenValidated(ctx);

                if (ctx.Principal is not null) Normalize(ctx.Principal);
            },
        };
    }

    /// <summary>纯函数版归一化，便于单元测试直接覆盖。</summary>
    public static void Normalize(ClaimsPrincipal principal)
    {
        if (principal?.Identity?.IsAuthenticated != true) return;
        if (principal.Identity is not ClaimsIdentity identity) return;

        // 先快照再添加，避免遍历 ClaimsIdentity.FindAll 时修改集合
        var roles = principal.FindAll("role")
            .Select(c => c.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        foreach (var role in roles)
        {
            if (!identity.HasClaim(ClaimTypes.Role, role))
                identity.AddClaim(new Claim(ClaimTypes.Role, role));
        }
    }
}
