using Microsoft.AspNetCore.Mvc;
using OctopusOMS.Api.Services;
using System.Security.Cryptography;
using System.Text;

namespace OctopusOMS.Api.Controllers;

/// <summary>WMS 发货回调 → 标记订单 shipped</summary>
[ApiController]
[Route("api/webhook")]
public class WebhookController(OrderService svc, TrackingWebhookService tracking, IConfiguration config) : ControllerBase
{
    private const string SignatureHeader = "X-Oms-Signature";

    /// <summary>CB-22 WMS 物流轨迹回执 → OMS 落库 + 平台回传。</summary>
    [HttpPost("wms/tracking")]
    public async Task<IActionResult> OnTracking([FromBody] WmsTrackingWebhook req)
    {
        if (!VerifySignature(out var err)) return Ok(new { code = 401, msg = err, data = (object?)null });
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
        if (!VerifySignature(out var err)) return Ok(new { code = 401, msg = err, data = (object?)null });
        var (data, error) = await svc.MarkShippedAsync(req.OmsOrderId, req.WmsOutboundOrderId);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已标记发货", data });
    }

    /// <summary>
    /// CB-39：HMAC 签名校验。仅当配置了 WmsSync:SharedSecret 时强制校验，
    /// 未配置时放行（向后兼容未带签名的历史客户端与测试环境）。
    /// </summary>
    private bool VerifySignature(out string error)
    {
        error = string.Empty;
        var secret = config["WmsSync:SharedSecret"];
        if (string.IsNullOrWhiteSpace(secret)) return true;
        if (!Request.Headers.TryGetValue(SignatureHeader, out var sig))
        {
            error = "缺少签名";
            return false;
        }
        Request.Body.Seek(0, SeekOrigin.Begin);
        using var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true);
        var body = reader.ReadToEndAsync().GetAwaiter().GetResult();
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var expected = "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLower();
        if (!string.Equals(sig.ToString(), expected, StringComparison.OrdinalIgnoreCase))
        {
            error = "签名验证失败";
            return false;
        }
        return true;
    }
}

public record WmsShippedRequest(long OmsOrderId, long? WmsOutboundOrderId);
