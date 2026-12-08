using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-22 物流轨迹采集、事件查询与异常告警闭环。</summary>
[Authorize]
[ApiController]
[Route("api/tracking")]
public class TrackingController(TrackingService svc) : ControllerBase
{
    [HttpGet("labels/{labelId:long}/events")]
    public async Task<IActionResult> Events(long labelId)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetEventsAsync(labelId) });

    [HttpPost("labels/{labelId:long}/events")]
    [RequirePermission(WmsPermissions.TrackingManage)]
    public async Task<IActionResult> Append(long labelId, [FromBody] TrackingEventInput req)
    {
        var (data, error) = await svc.AppendAsync(labelId, req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "轨迹已采集", data });
    }

    [HttpGet("alerts")]
    public async Task<IActionResult> Alerts([FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetAlertsAsync(status) });

    [HttpPut("alerts/{alertId:long}/close")]
    [RequirePermission(WmsPermissions.TrackingManage)]
    public async Task<IActionResult> CloseAlert(long alertId, [FromBody] CloseAlertRequest req)
    {
        var (data, error) = await svc.CloseAlertAsync(alertId, req.Note);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "告警已关闭", data });
    }
}

public record CloseAlertRequest(string? Note);
