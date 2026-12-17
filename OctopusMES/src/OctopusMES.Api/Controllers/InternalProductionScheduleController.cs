using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Controllers;

/// <summary>
/// YE-28 排产查询内部接口：供 OMS 履约聚合 / CRM 工作台调用（非浏览器）。
/// 鉴权沿用共享约定：X-Internal-Secret: {InternalApi:SharedSecret}，与其它子系统 internal 接口一致。
/// 只读按 SKU 返回已排产工单时间轴；入口 SKU 由上游已鉴权订单行提供，不暴露全厂数据。
/// </summary>
[ApiController]
[Route("api/internal/production-schedule")]
public class InternalProductionScheduleController(
    ProductionScheduleQueryService query,
    IConfiguration config,
    IHostEnvironment env) : ControllerBase
{
    private string? SharedSecret => InternalApiSecret.Resolve(config, env);
    private bool Authorized() =>
        SharedSecret is not null
        && InternalApiSecret.Matches(Request.Headers["X-Internal-Secret"].FirstOrDefault(), SharedSecret);

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Get([FromQuery] string skuCode)
    {
        if (SharedSecret is null) return StatusCode(403, new { code = 403, msg = "内部接口未配置" });
        if (!Authorized()) return Unauthorized(new { code = 401, msg = "无权访问" });
        if (string.IsNullOrWhiteSpace(skuCode))
            return Ok(new { code = 400, msg = "skuCode 必填", data = (object?)null });

        var data = await query.QueryAsync(skuCode);
        return Ok(new { code = 200, msg = "ok", data });
    }
}
