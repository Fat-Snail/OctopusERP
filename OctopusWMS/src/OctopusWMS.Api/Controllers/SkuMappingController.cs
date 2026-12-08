using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/sku-mappings")]
public class SkuMappingController(SkuMappingService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? platform, [FromQuery] string? keyword)
    {
        var data = await svc.GetListAsync(platform, keyword);
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>拉单时按平台 SKU 解析本库 SKU。</summary>
    [HttpGet("resolve")]
    public async Task<IActionResult> Resolve([FromQuery] string platform, [FromQuery] string platformSku, [FromQuery] string? shopId)
    {
        var data = await svc.ResolveAsync(platform, platformSku, shopId);
        if (data is null) return Ok(new { code = 404, msg = "映射不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>批量解析 + 套装数量展开。</summary>
    [HttpPost("expand")]
    [RequirePermission(WmsPermissions.MasterManage)]
    public async Task<IActionResult> Expand([FromBody] ExpandRequest req)
    {
        var lines = (req.Lines ?? Array.Empty<PlatformSkuLine>())
            .Select(x => new PlatformSkuLine(x.PlatformSku, x.Quantity, x.ShopId));
        var data = await svc.ExpandAsync(req.Platform ?? "", lines);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPut]
    [RequirePermission(WmsPermissions.MasterManage)]
    public async Task<IActionResult> Upsert([FromBody] WmsSkuMapping req)
    {
        var data = await svc.UpsertAsync(req);
        if (data is null) return Ok(new { code = 400, msg = "平台/SKU 编码不能为空", data = (object?)null });
        return Ok(new { code = 200, msg = "保存成功", data });
    }

    [HttpDelete("{id}")]
    [RequirePermission(WmsPermissions.MasterManage)]
    public async Task<IActionResult> Delete(long id)
    {
        var ok = await svc.DeleteAsync(id);
        return Ok(new { code = ok ? 200 : 404, msg = ok ? "删除成功" : "映射不存在", data = (object?)null });
    }
}

public record ExpandRequest(string? Platform, PlatformSkuLine[]? Lines);
