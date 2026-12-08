using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusOA.Api.DTOs;
using OctopusOA.Api.Services;

namespace OctopusOA.Api.Controllers;

/// <summary>部门同步接口（由 UMC 调用，HMAC 签名验证）</summary>
[ApiController]
[AllowAnonymous]
public class DeptSyncController : ControllerBase
{
    private readonly ContactService _service;
    private readonly IConfiguration _config;
    private readonly IHostEnvironment _env;

    public DeptSyncController(ContactService service, IConfiguration config, IHostEnvironment env)
    {
        _service = service;
        _config = config;
        _env = env;
    }

    [HttpPost("/api/contact/dept/sync")]
    public async Task<IActionResult> Sync()
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();

        // HMAC-SHA256 签名验证（fail-closed：漏配密钥不得等于不验签）
        var secret = InternalSyncSecrets.Resolve(_config, _env);
        if (secret is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { code = 503, msg = "服务端未配置 UserSync:SharedSecret，内部接口已拒绝" });

        if (!InternalSyncSecrets.Matches(body, Request.Headers["X-Sync-Signature"].FirstOrDefault(), secret))
            return Unauthorized(new { code = 401, msg = "签名验证失败" });

        var payload = JsonSerializer.Deserialize<DeptSyncPayload>(body,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        if (payload == null)
            return BadRequest(new { code = 400, msg = "无效的请求体" });

        _service.SyncDept(payload);
        return Ok(new { code = 200, msg = payload.Action == "delete" ? "删除成功" : "同步成功" });
    }
}
