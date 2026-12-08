using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/customs-products")]
public class CustomsProductController(CustomsProductService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? keyword)
    {
        var data = await svc.GetListAsync(keyword);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("by-product/{plmProductId}")]
    public async Task<IActionResult> GetByProduct(long plmProductId)
    {
        var data = await svc.GetByProductAsync(plmProductId);
        if (data is null) return Ok(new { code = 404, msg = "跨境档案不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    /// <summary>跨境下单/出库前校验：返回缺失的申报要素，空数组表示通过。</summary>
    [HttpPost("validate")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> Validate([FromBody] ValidateRequest req)
    {
        var errors = await svc.ValidateAsync(req.PlmProductIds ?? Array.Empty<long>());
        return Ok(new { code = 200, msg = "ok", data = new { valid = errors.Count == 0, errors } });
    }

    [HttpPut]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> Upsert([FromBody] WmsCustomsProduct req)
    {
        var data = await svc.UpsertAsync(req);
        if (data is null) return Ok(new { code = 400, msg = "PlmProductId 无效", data = (object?)null });
        return Ok(new { code = 200, msg = "保存成功", data });
    }

    [HttpDelete("{id}")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> Delete(long id)
    {
        var ok = await svc.DeleteAsync(id);
        return Ok(new { code = ok ? 200 : 404, msg = ok ? "删除成功" : "档案不存在", data = (object?)null });
    }
}

public record ValidateRequest(long[]? PlmProductIds);
