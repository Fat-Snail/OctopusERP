using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusOA.Api.Services;
using System.Text;

namespace OctopusOA.Api.Controllers;

/// <summary>
/// 内部通知推送接口。
///
/// 原实现的分支是「配了密钥才验签，没配就直接发通知」——漏配等于把
/// 「给指定用户/全员发通知」的入口公开（可被用来刷屏、伪造系统通知）。
/// 现在统一为 **fail-closed**：先读 body、再验签，验不过就拒绝，没有旁路分支。
/// </summary>
[ApiController]
[Route("api/internal")]
public class InternalNotifyController(
    NotificationService notificationService,
    IConfiguration config,
    IHostEnvironment env) : ControllerBase
{
    [HttpPost("notify")]
    public async Task<IActionResult> Notify()
    {
        var secret = InternalSyncSecrets.Resolve(
            config, env, InternalSyncSecrets.NotifyConfigKey, InternalSyncSecrets.NotifyDevelopmentDefault);
        if (secret is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { code = 503, msg = "服务端未配置 InternalNotify:SharedSecret，内部接口已拒绝" });

        Request.Body.Seek(0, SeekOrigin.Begin);
        using var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true);
        var body = await reader.ReadToEndAsync();
        Request.Body.Position = 0;

        if (!InternalSyncSecrets.Matches(body, Request.Headers["X-Notify-Signature"].FirstOrDefault(), secret))
            return Unauthorized(new { code = 401, msg = "签名验证失败" });

        var req = System.Text.Json.JsonSerializer.Deserialize<NotifyRequest>(body,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (req == null) return BadRequest(new { code = 400, msg = "无效的请求体" });

        if (req.UserId.HasValue)
            await notificationService.NotifyUserAsync(req.UserId.Value, req.Type ?? "info", req.Message ?? "");
        else
            await notificationService.NotifyAllAsync(req.Type ?? "info", req.Message ?? "");

        return Ok(new { code = 200, msg = "ok" });
    }
}

public record NotifyRequest(long? UserId, string? Type, string? Message);
