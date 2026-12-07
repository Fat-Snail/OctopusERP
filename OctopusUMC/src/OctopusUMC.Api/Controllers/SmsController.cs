using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OctopusUMC.Api.DTOs;
using OctopusUMC.Api.Services;

namespace OctopusUMC.Api.Controllers;

/// <summary>FR-09 短信服务：验证码发送/校验 + 发送记录查询（凭证缺失时自动仿真）。</summary>
[ApiController]
[Route("api/sms")]
public class SmsController(SmsService sms, IOptions<SmsSettings> options) : ControllerBase
{
    public record SendCodeRequest(string Phone, string BizType = "login_code");
    public record VerifyCodeRequest(string Phone, string BizType, string Code);

    /// <summary>发送验证码（匿名可用，用于登录/重置等场景）</summary>
    [HttpPost("send-code")]
    [AllowAnonymous]
    public async Task<ApiResponse<object?>> SendCode([FromBody] SendCodeRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Phone) || req.Phone.Length < 11)
            return ApiResponse<object?>.Fail("手机号格式不正确", 400);
        var result = await sms.SendCodeAsync(req.Phone, req.BizType, ct);
        if (!result.Success) return ApiResponse<object?>.Fail(result.Error ?? "短信发送失败", 500);

        // 仿真模式回传验证码，便于无凭证环境端到端验证；真实通道 code 为 null，绝不回传。
        var data = new
        {
            simulated = sms.ActiveProvider == "simulated",
            provider = sms.ActiveProvider,
            code = await sms.PeekCode(req.Phone, req.BizType, ct),
        };
        return ApiResponse<object?>.Success(data, "验证码已发送");
    }

    /// <summary>校验验证码（校验后即失效）</summary>
    [HttpPost("verify-code")]
    [AllowAnonymous]
    public async Task<ApiResponse<object?>> VerifyCode([FromBody] VerifyCodeRequest req, CancellationToken ct)
    {
        var ok = await sms.VerifyCodeAsync(req.Phone, req.BizType, req.Code, ct);
        return ok
            ? ApiResponse<object?>.Success(null, "校验通过")
            : ApiResponse<object?>.Fail("验证码错误或已失效", 400);
    }

    /// <summary>查询发送记录（需认证，手机号已脱敏存储）</summary>
    [HttpGet("records")]
    [Microsoft.AspNetCore.Authorization.Authorize]
    [OctopusUMC.Api.Attributes.HasPermission("monitor:sms:list")]
    public async Task<ApiResponse<object?>> Records([FromQuery] string? phone, [FromQuery] string? bizType, [FromQuery] int take = 200)
    {
        var rows = await sms.GetRecordsAsync(phone, bizType, take);
        return ApiResponse<object?>.Success(rows);
    }

    /// <summary>当前短信通道诊断</summary>
    [HttpGet("provider")]
    [AllowAnonymous]
    public ApiResponse<object?> Provider() => ApiResponse<object?>.Success(new
    {
        provider = sms.ActiveProvider,
        simulated = options.Value.IsSimulated,
        signName = options.Value.SignName,
    });
}
