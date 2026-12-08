using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-06 计量/材积换算与计费重（头程、尾程共用）。</summary>
[Authorize]
[ApiController]
[Route("api/measurement")]
public class MeasurementController(MeasurementService svc) : ControllerBase
{
    [HttpGet("convert")]
    public IActionResult Convert([FromQuery] decimal value, [FromQuery] string from, [FromQuery] string to)
    {
        var (result, error) = svc.Convert(value, from, to);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = new { value, from, to, converted = result } });
    }

    [HttpPost("chargeable")]
    [RequirePermission(WmsPermissions.MeasurementManage)]
    public IActionResult Chargeable([FromBody] ChargeableWeightRequest req)
    {
        var (volumetric, chargeable, error) = svc.Calculate(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = new { volumetricWeightKg = volumetric, chargeableWeightKg = chargeable } });
    }

    [HttpGet("products/{plmProductId:long}")]
    public async Task<IActionResult> Product(long plmProductId)
    {
        var data = await svc.CalculateForProductAsync(plmProductId);
        if (data is null) return Ok(new { code = 404, msg = "商品未建立跨境档案", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }
}
