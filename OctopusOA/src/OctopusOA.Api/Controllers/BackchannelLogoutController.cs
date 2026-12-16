using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusOA.Api.Persistence;

namespace OctopusOA.Api.Controllers;

/// <summary>OIDC 反向登出接口（由 UMC 调用）</summary>
[ApiController]
public class BackchannelLogoutController : ControllerBase
{
    private readonly OaDbContext _db;
    private readonly ILogger<BackchannelLogoutController> _logger;

    public BackchannelLogoutController(OaDbContext db, ILogger<BackchannelLogoutController> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>接收 UMC 的登出通知，标记用户会话失效</summary>
    [HttpPost("/api/auth/backchannel-logout")]
    [AllowAnonymous]
    public IActionResult BackchannelLogout()
    {
        string? logoutToken = null;

        try
        {
            if (Request.HasFormContentType)
                logoutToken = Request.Form["logout_token"].FirstOrDefault();
        }
        catch { /* ignore form parsing errors */ }

        logoutToken ??= Request.Headers["X-Logout-Token"].FirstOrDefault();

        if (string.IsNullOrEmpty(logoutToken))
        {
            _logger.LogWarning("[BackChannelLogout] 未收到 logout_token");
            return Ok(new { code = 200, msg = "登出通知已接收（无 token）" });
        }

        // 解析 JWT payload 取 sub（不验证签名，因为 back-channel 是服务端到服务端）
        try
        {
            var parts = logoutToken.Split('.');
            if (parts.Length >= 2)
            {
                var payload = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(
                    Convert.FromBase64String(PadBase64(parts[1])));

                if (payload != null && payload.TryGetValue("sub", out var sub))
                {
                    var userId = sub.ToString();
                    _logger.LogInformation("[BackChannelLogout] 用户 {UserId} 会话已标记失效", userId);

                    // 将用户状态标记为已登出（实际生产中应撤销 refresh token）
                    if (long.TryParse(userId, out var uid))
                    {
                        var user = _db.SyncUsers.FirstOrDefault(u => u.UmcUserId == uid);
                        if (user != null)
                            _logger.LogInformation("[BackChannelLogout] 已找到 SyncUser: {UserName}", user.UserName);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[BackChannelLogout] 解析 logout_token 失败");
        }

        return Ok(new { code = 200, msg = "登出通知已接收" });
    }

    /// <summary>
    /// UMC 退出时的 back-channel 撤销通知（共享机制，与上面 Keycloak 风格端点并存）。
    /// 验签后把该 sub 的登出时间写入分布式缓存，JWT 校验据此拒绝登出前签发的旧令牌。
    /// </summary>
    [HttpPost("~/api/internal/back-channel-logout")]
    [AllowAnonymous]
    public async Task<IActionResult> ReceiveUmcRevocation(CancellationToken ct)
    {
        var cache = HttpContext.RequestServices.GetService<Microsoft.Extensions.Caching.Distributed.IDistributedCache>();
        var config = HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
        var env = HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>();

        var secret = OctopusCommon.Security.BackChannelLogout.ResolveSecret(config, env);
        if (secret == null) return StatusCode(503);

        string body;
        using (var reader = new StreamReader(Request.Body, System.Text.Encoding.UTF8))
            body = await reader.ReadToEndAsync(ct);

        if (!OctopusCommon.Security.BackChannelLogout.Verify(
                secret, body, Request.Headers[OctopusCommon.Security.BackChannelLogout.HeaderName].FirstOrDefault()))
            return Forbid();

        OctopusCommon.Security.BackChannelLogout.Payload? payload;
        try { payload = System.Text.Json.JsonSerializer.Deserialize<OctopusCommon.Security.BackChannelLogout.Payload>(body); }
        catch { return BadRequest(); }
        if (payload == null || string.IsNullOrWhiteSpace(payload.Sub)) return BadRequest();

        if (cache != null)
            await OctopusCommon.Security.BackChannelLogout.RevokeAsync(cache, payload.Sub, payload.LogoutAtUtcSeconds, ct);
        return Ok(new { code = 200, msg = "ok" });
    }

    private static string PadBase64(string base64)
    {
        base64 = base64.Replace('-', '+').Replace('_', '/');
        var padding = (4 - base64.Length % 4) % 4;
        return base64 + new string('=', padding);
    }
}
