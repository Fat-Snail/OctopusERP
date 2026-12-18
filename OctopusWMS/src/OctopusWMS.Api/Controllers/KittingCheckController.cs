using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>
/// YE-28 齐套检查（登录态，浏览器用）：库存页「齐套检查」入口。
/// 与内部接口 InternalKittingController 共用 KittingService，仅鉴权方式不同（JWT 而非共享密钥）。
/// </summary>
[Authorize]
[ApiController]
[Route("api/kitting")]
public class KittingCheckController(KittingService kitting) : ControllerBase
{
    [HttpGet("check")]
    public async Task<IActionResult> Check([FromQuery] string skuCode, [FromQuery] decimal quantity = 1m)
    {
        if (string.IsNullOrWhiteSpace(skuCode))
            return Ok(new { code = 400, msg = "请选择或输入成品 SKU", data = (object?)null });
        if (quantity <= 0) quantity = 1m;

        var data = await kitting.ComputeAsync(skuCode, quantity);
        return Ok(new { code = 200, msg = "ok", data });
    }
}
