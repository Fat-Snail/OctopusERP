using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>
/// YE-28 物料齐套内部接口：供 OMS 履约聚合 / CRM 工作台调用（非浏览器）。
/// 鉴权沿用 WMS 既有约定：X-Internal-Secret: {InternalApi:SharedSecret}，与 internal/by-product 一致。
/// 不暴露全公司数据——按传入 SKU 实时算，入口 SKU 由上游已鉴权订单行提供。
/// </summary>
[ApiController]
[Route("api/internal/kitting")]
public class InternalKittingController(KittingService kitting, IConfiguration config, IHostEnvironment env) : ControllerBase
{
    private string? SharedSecret => InternalApiSecret.Resolve(config, env);
    private bool Authorized() =>
        SharedSecret is not null
        && InternalApiSecret.Matches(Request.Headers["X-Internal-Secret"].FirstOrDefault(), SharedSecret);

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Get([FromQuery] string skuCode, [FromQuery] decimal quantity = 1m)
    {
        if (SharedSecret is null) return StatusCode(403, new { code = 403, msg = "内部接口未配置" });
        if (!Authorized()) return Unauthorized(new { code = 401, msg = "无权访问" });
        if (string.IsNullOrWhiteSpace(skuCode))
            return Ok(new { code = 400, msg = "skuCode 必填", data = (object?)null });
        if (quantity <= 0) quantity = 1m;

        var data = await kitting.ComputeAsync(skuCode, quantity);
        return Ok(new { code = 200, msg = "ok", data });
    }
}
