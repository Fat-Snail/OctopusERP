using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Controllers;

/// <summary>
/// 齐套 BOM 内部接口：供 WMS 在演示档案未命中时按 SKU 取成品 BOM 明细（只读）。
/// 鉴权沿用共享约定：X-Internal-Secret: {InternalApi:SharedSecret}。
/// 入口 SKU 由上游已鉴权订单行提供，不暴露全量 BOM。
/// </summary>
[ApiController]
[Route("api/internal/kitting-bom")]
public class InternalKittingBomController(
    KittingBomQueryService query,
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
