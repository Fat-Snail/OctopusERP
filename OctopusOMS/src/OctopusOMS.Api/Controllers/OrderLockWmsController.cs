using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusOMS.Api.Services;

namespace OctopusOMS.Api.Controllers;

/// <summary>
/// WMS 库存查询反查 OMS 订单锁库的内部接口。
/// 鉴权：X-Oms-Signature = sha256={HMAC-SHA256(body, WmsSync:SharedSecret)}，与 WMS 推送 OMS 的签名口径一致。
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/internal/wms/order-locks")]
public class OrderLockWmsController(OrderLockWmsQueryService query, IConfiguration config) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    [HttpPost("summary")]
    public async Task<IActionResult> Summary()
    {
        var (body, err) = await ReadSignedBodyAsync();
        if (err is not null) return Ok(new { code = 401, msg = err, data = (object?)null });

        var req = string.IsNullOrWhiteSpace(body)
            ? new WmsLockSummaryRequest()
            : JsonSerializer.Deserialize<WmsLockSummaryRequest>(body, JsonOpts) ?? new WmsLockSummaryRequest();
        var map = await query.GetSummaryAsync(req.Keys ?? []);
        return Ok(new { code = 200, msg = "ok", data = map });
    }

    [HttpPost("detail")]
    public async Task<IActionResult> Detail()
    {
        var (body, err) = await ReadSignedBodyAsync();
        if (err is not null) return Ok(new { code = 401, msg = err, data = (object?)null });

        var req = string.IsNullOrWhiteSpace(body)
            ? new WmsLockDetailRequest()
            : JsonSerializer.Deserialize<WmsLockDetailRequest>(body, JsonOpts) ?? new WmsLockDetailRequest();
        if (string.IsNullOrWhiteSpace(req.Sku) || string.IsNullOrWhiteSpace(req.WarehouseCode))
            return Ok(new { code = 400, msg = "缺少 sku 或 warehouseCode", data = (object?)null });

        return Ok(new { code = 200, msg = "ok", data = await query.GetDetailAsync(req.Sku, req.WarehouseCode) });
    }

    private async Task<(string Body, string? Error)> ReadSignedBodyAsync()
    {
        var secret = config["WmsSync:SharedSecret"];
        if (string.IsNullOrWhiteSpace(secret)) return (string.Empty, null);

        Request.EnableBuffering();
        using var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true);
        var body = await reader.ReadToEndAsync();
        Request.Body.Position = 0;
        var sig = Request.Headers["X-Oms-Signature"].FirstOrDefault() ?? string.Empty;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var expected = "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        if (sig.Length != expected.Length
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(sig), Encoding.UTF8.GetBytes(expected)))
            return (string.Empty, "签名验证失败");
        return (body, null);
    }

    public sealed record WmsLockSummaryRequest(List<WmsLockKey>? Keys = null);
    public sealed record WmsLockDetailRequest(string? Sku = null, string? WarehouseCode = null);
}
