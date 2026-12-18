using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Security;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Controllers;

/// <summary>
/// 销售出库状态内部接口（CRM 工作台聚合用，非浏览器）：按平台订单号只读对应出库单的
/// 单号/状态/发货时间，不暴露库存与其它单据。鉴权沿用 X-Internal-Secret。
/// </summary>
[ApiController]
[Route("api/internal/outbound-status")]
public class InternalOutboundStatusController(
    WmsDbContext db, IConfiguration config, IHostEnvironment env) : ControllerBase
{
    private string? SharedSecret => InternalApiSecret.Resolve(config, env);
    private bool Authorized() =>
        SharedSecret is not null
        && InternalApiSecret.Matches(Request.Headers["X-Internal-Secret"].FirstOrDefault(), SharedSecret);

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Get([FromQuery] string externalOrderNo, CancellationToken ct = default)
    {
        if (SharedSecret is null) return StatusCode(403, new { code = 403, msg = "内部接口未配置" });
        if (!Authorized()) return Unauthorized(new { code = 401, msg = "无权访问" });
        if (string.IsNullOrWhiteSpace(externalOrderNo))
            return Ok(new { code = 400, msg = "externalOrderNo 必填", data = (object?)null });

        var key = externalOrderNo.Trim();
        var outbound = await db.OutboundOrders.AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.PlatformOrderNo == key, ct);

        if (outbound is null)
            return Ok(new { code = 200, msg = "ok", data = (object?)null });

        return Ok(new
        {
            code = 200,
            msg = "ok",
            data = new
            {
                outboundCode = outbound.OutboundCode,
                status = outbound.Status,
                recipient = outbound.Recipient,
                shippedAt = outbound.ShippedAt,
                items = outbound.Items.Select(i => new
                {
                    skuCode = i.SkuCode,
                    requestedQty = i.RequestedQty,
                }).ToList(),
            },
        });
    }
}
