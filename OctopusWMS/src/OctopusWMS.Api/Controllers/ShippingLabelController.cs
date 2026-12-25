using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/shipping-labels")]
public class ShippingLabelController(ShippingLabelService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20, [FromQuery] string? rules = null)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetListAsync(status, pageNum, pageSize, rules) });

    [HttpGet("outbound/{outboundId:long}")]
    public async Task<IActionResult> GetByOutbound(long outboundId)
    {
        var data = await svc.GetByOutboundAsync(outboundId);
        if (data is null) return Ok(new { code = 404, msg = "面单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost("outbound/{outboundId:long}")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    public async Task<IActionResult> Create(long outboundId)
    {
        var (data, error) = await svc.CreateAsync(outboundId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "面单已生成", data });
    }

    [HttpPut("{labelId:long}/tracking")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    public async Task<IActionResult> Advance(long labelId, [FromBody] TrackingRequest req)
    {
        var (data, error) = await svc.AdvanceTrackingAsync(labelId, req.Status);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "轨迹已更新", data });
    }
}

public record TrackingRequest(string Status);
