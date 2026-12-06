using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Services;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>P1a：WMS 业务页面读取 PLM 商品详情（只读聚合，不改主数据）。</summary>
[Authorize]
[ApiController]
[Route("api/plm/products")]
public class PlmProductController(PlmProductService svc, DataScopeService dataScope) : ControllerBase
{
    [HttpGet("{plmProductId:long}")]
    public async Task<IActionResult> Get(long plmProductId)
    {
        var data = await svc.GetAsync(plmProductId);
        var scope = await dataScope.GetEffectiveScopeAsync();
        if (data is null)
            return Ok(new { code = 404, msg = "PLM 商品详情不可用（未配置或跨系统不可达）", data = (object?)null, scope });
        return Ok(new { code = 200, msg = "ok", data, scope });
    }

    [HttpPost("batch")]
    public async Task<IActionResult> Batch([FromBody] BatchRequest req)
    {
        var data = await svc.GetBatchAsync(req.ProductIds ?? []);
        return Ok(new { code = 200, msg = "ok", data, scope = await dataScope.GetEffectiveScopeAsync() });
    }
}

public sealed record BatchRequest(long[]? ProductIds);
