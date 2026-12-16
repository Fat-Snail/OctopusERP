using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace OctopusCommon.Security;

/// <summary>
/// 给 JwtBearerOptions 追加「back-channel 撤销检查」，不改各后端原有配置 lambda。
/// 各后端只需注册：<c>builder.Services.AddSingleton&lt;IPostConfigureOptions&lt;JwtBearerOptions&gt;&gt;, BackChannelTokenValidator&gt;()</c>
/// 并在 DI 中已有 IDistributedCache（各后端已注册 Redis/内存缓存）。
///
/// 判定：token 的 sub 若被 UMC 通知登出，且 token 签发时间 iat 早于登出时间 → 拒绝。
/// 缓存不可用或解析失败一律放行（主认证仍由签名校验保证，本层只是旧令牌的额外防护）。
/// </summary>
public sealed class BackChannelTokenValidator(IServiceProvider services)
    : IPostConfigureOptions<JwtBearerOptions>
{
    public void PostConfigure(string? name, JwtBearerOptions options)
    {
        // 包装已有事件，避免覆盖各后端自定义逻辑
        var prior = options.Events;
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = prior?.OnMessageReceived,
            OnAuthenticationFailed = prior?.OnAuthenticationFailed,
            OnChallenge = prior?.OnChallenge,
            OnForbidden = prior?.OnForbidden,
            OnTokenValidated = async ctx =>
            {
                if (prior?.OnTokenValidated != null) await prior.OnTokenValidated(ctx);
                if (ctx.Principal?.Identity?.IsAuthenticated != true) return;

                var sub = ctx.Principal.FindFirst("sub")?.Value
                          ?? ctx.Principal.FindFirst("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier")?.Value;
                var iatRaw = ctx.Principal.FindFirst("iat")?.Value;
                if (string.IsNullOrEmpty(sub) || !long.TryParse(iatRaw, out var iat)) return;

                using var scope = services.CreateScope();
                var cache = scope.ServiceProvider.GetService<IDistributedCache>();
                if (await BackChannelLogout.IsRevokedAsync(cache, sub, iat, ctx.HttpContext.RequestAborted))
                {
                    ctx.Fail("令牌已被登出撤销");
                }
            },
        };
    }
}
