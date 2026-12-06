using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Services;

namespace OctopusOMS.Api.Controllers;

/// <summary>
/// V2 P2：OMS 订单/售后明细读取 PLM 商品详情（只读聚合，不改主数据）。
///
/// 为什么不让前端直连 PLM：
/// - 前端直连会绕过 OMS 的鉴权与跨系统状态登记；
/// - PLM 密钥不应下发到浏览器；
/// - 统一走这里，PLM 不可达时返回 404 + 提示，前端降级为本地商品名快照。
/// </summary>
[Authorize]
[ApiController]
[Route("api/plm/products")]
public class PlmProductController(PlmProductService svc) : ControllerBase
{
    [HttpGet("{plmProductId:long}")]
    public async Task<IActionResult> Get(long plmProductId)
    {
        var data = await svc.GetAsync(plmProductId);
        if (data is null)
            return Ok(new { code = 404, msg = "PLM 商品详情不可用（未配置或跨系统不可达）", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost("batch")]
    public async Task<IActionResult> Batch([FromBody] BatchRequest req)
    {
        var data = await svc.GetBatchAsync(req.ProductIds ?? []);
        return Ok(new { code = 200, msg = "ok", data });
    }

    public sealed class BatchRequest
    {
        public long[]? ProductIds { get; set; }
    }
}
