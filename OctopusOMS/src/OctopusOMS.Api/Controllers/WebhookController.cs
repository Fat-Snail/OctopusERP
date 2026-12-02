using Microsoft.AspNetCore.Mvc;
using OctopusOMS.Api.Services;

namespace OctopusOMS.Api.Controllers;

/// <summary>WMS 发货回调 → 标记订单 shipped</summary>
[ApiController]
[Route("api/webhook")]
public class WebhookController(OrderService svc, TrackingWebhookService tracking) : ControllerBase
{
    /// <summary>CB-22 WMS 物流轨迹回执 → OMS 落库 + 平台回传。</summary>
    [HttpPost("wms/tracking")]
    public async Task<IActionResult> OnTracking([FromBody] WmsTrackingWebhook req)
    {
        var (data, created, error) = await tracking.ReceiveAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = created ? "轨迹已接收" : "轨迹重复，已忽略", data });
    }

    [HttpGet("wms/tracking")]
    public async Task<IActionResult> ListTracking([FromQuery] string? trackingNo)
        => Ok(new { code = 200, msg = "ok", data = await tracking.GetEventsAsync(trackingNo) });

    [HttpPost("wms/shipped")]
    public async Task<IActionResult> OnShipped([FromBody] WmsShippedRequest req)
    {
        var (data, error) = await svc.MarkShippedAsync(req.OmsOrderId, req.WmsOutboundOrderId);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已标记发货", data });
    }
}

public record WmsShippedRequest(long OmsOrderId, long? WmsOutboundOrderId);
