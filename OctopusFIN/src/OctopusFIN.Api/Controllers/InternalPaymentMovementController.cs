using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

/// <summary>
/// 货款动向内部接口（CRM 销售流程看板聚合用，非浏览器）：
/// 返回定金 / 已结单 / 未收余额 + 本月/本季度/半年/上年成交量与回款。
/// 范围：salesRepId &gt; 0 仅该业务员（CRM 侧按当前登录用户判定后传入）；0 = 全量（管理员视角）。
/// 鉴权沿用共享约定：X-Internal-Secret: {InternalApi:SharedSecret}。
/// </summary>
[ApiController]
[Route("api/internal/payment-movement")]
public class InternalPaymentMovementController(
    PaymentMovementService svc, IConfiguration config, IHostEnvironment env) : ControllerBase
{
    private string? SharedSecret => InternalApiSecret.Resolve(config, env);
    private bool Authorized() =>
        SharedSecret is not null
        && InternalApiSecret.Matches(Request.Headers["X-Internal-Secret"].FirstOrDefault(), SharedSecret);

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Get([FromQuery] long salesRepId = 0, CancellationToken ct = default)
    {
        if (SharedSecret is null) return StatusCode(403, new { code = 403, msg = "内部接口未配置" });
        if (!Authorized()) return Unauthorized(new { code = 401, msg = "无权访问" });

        var data = await svc.GetAsync(salesRepId > 0 ? salesRepId : null, null, ct);
        return Ok(new { code = 200, msg = "ok", data });
    }
}
