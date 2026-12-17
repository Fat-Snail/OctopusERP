using System.Text;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Security;
using OctopusUMC.Infrastructure.Persistence;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;

namespace OctopusUMC.Api.Services;

/// <summary>
/// 用户登出时的服务端收尾：
/// 1. 撤销该用户在 UMC（OpenIddict）签发的所有 token（含 refresh token），
///    从根源让任何子系统持有的旧令牌无法续期；
/// 2. 通过 back-channel 主动通知各子系统后端「该用户在此时刻登出」，
///    后端据此拒绝登出前签发的旧 access_token。
///
/// 两个登出端点（/api/account/logout 与 /connect/logout）都调用本服务。
/// 通知失败不阻断本地登出（best-effort），并记录日志。
/// </summary>
public sealed class LogoutNotifier(
    ApplicationDbContext db,
    IHttpClientFactory httpFactory,
    IConfiguration config,
    IHostEnvironment env,
    ILogger<LogoutNotifier> logger)
{
    /// <summary>需要通知的子系统后端 base URL（与健康检查端点同机）。</summary>
    private static readonly string[] BackendUrls =
    [
        "http://localhost:5002", // OA
        "http://localhost:5003", // PLM
        "http://localhost:5004", // CRM
        "http://localhost:5005", // WMS
        "http://localhost:5006", // MES
        "http://localhost:5007", // FIN
        "http://localhost:5008", // HRM
        "http://localhost:5009", // OMS
    ];

    public async Task NotifyAsync(long userId, CancellationToken ct = default)
    {
        var sub = userId.ToString();
        var logoutAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // 1) 撤销 UMC 侧全部 token（含 refresh token）——authoritative
        // 批量单条 UPDATE：历史实现逐条 tokenManager.TryRevokeAsync，每条一次 SaveChanges；
        // admin 累积 4600+ token 时登出耗时 35~51 秒（超过前端 3 秒兜底），刷新会打断请求，
        // 导致 Cookie 没清、刷新又恢复登录。
        try
        {
            await db.Set<OpenIddictEntityFrameworkCoreToken>()
                .Where(t => t.Subject == sub && (t.Status == null || t.Status != OpenIddictConstants.Statuses.Revoked))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.Status, OpenIddictConstants.Statuses.Revoked), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[LogoutNotifier] 撤销用户 {UserId} 的 OIDC token 失败", userId);
        }

        // 2) back-channel 通知各子系统
        var body = BackChannelLogout.Serialize(new BackChannelLogout.Payload(sub, logoutAt));
        var secret = BackChannelLogout.ResolveSecret(config, env);
        if (secret == null)
        {
            logger.LogWarning("[LogoutNotifier] 未配置 {Key}，跳过 back-channel 通知", BackChannelLogout.SecretConfigKey);
            return;
        }

        var signature = BackChannelLogout.Sign(secret, body);
        using var http = httpFactory.CreateClient();
        // 并发通知 + 单次 2 秒上限：任何一个子系统挂起都不能拖住 UMC 登出响应
        // （响应未返回前 Set-Cookie 清不掉，用户刷新就会恢复登录）。
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        await Task.WhenAll(BackendUrls.Select(async baseUrl =>
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/internal/back-channel-logout");
                req.Content = new StringContent(body, Encoding.UTF8, "application/json");
                req.Headers.Add(BackChannelLogout.HeaderName, signature);
                using var resp = await http.SendAsync(req, timeout.Token);
                if (!resp.IsSuccessStatusCode)
                    logger.LogWarning("[LogoutNotifier] back-channel 通知 {Url} 返回 {Status}", baseUrl, resp.StatusCode);
            }
            catch (Exception ex)
            {
                // 某个子系统未启动不影响其它系统；best-effort
                logger.LogDebug(ex, "[LogoutNotifier] back-channel 通知 {Url} 失败", baseUrl);
            }
        }));
    }
}
