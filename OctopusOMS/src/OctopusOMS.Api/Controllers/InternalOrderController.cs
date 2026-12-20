using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Security;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Controllers;

/// <summary>
/// 销售看板内部接口（CRM 工作台聚合用，非浏览器）：只读订单与订单行，
/// 按调用方传入的 createdBy 做行级范围（0 = 全量，仅管理员视角由 CRM 侧判定后传入）。
/// 鉴权沿用共享约定：X-Internal-Secret: {InternalApi:SharedSecret}。
/// </summary>
[ApiController]
[Route("api/internal/orders")]
public class InternalOrderController(
    OmsDbContext db, IConfiguration config, IHostEnvironment env) : ControllerBase
{
    private string? SharedSecret => InternalApiSecret.Resolve(config, env);
    private bool Authorized() =>
        SharedSecret is not null
        && InternalApiSecret.Matches(Request.Headers["X-Internal-Secret"].FirstOrDefault(), SharedSecret);

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> List([FromQuery] long createdBy = 0, CancellationToken ct = default)
    {
        if (SharedSecret is null) return StatusCode(403, new { code = 403, msg = "内部接口未配置" });
        if (!Authorized()) return Unauthorized(new { code = 401, msg = "无权访问" });

        var q = db.Orders.AsNoTracking().Include(o => o.Items).AsQueryable();
        if (createdBy > 0) q = q.Where(o => o.CreatedBy == createdBy);

        var rows = await q.OrderByDescending(o => o.OrderDate).ThenBy(o => o.OrderId).ToListAsync(ct);
        var data = rows.Select(o => new
        {
            orderId = o.OrderId,
            orderNo = o.OrderNo,
            externalOrderNo = o.ExternalOrderNo,
            customerName = o.CustomerName,
            status = o.Status,
            orderDate = o.OrderDate,
            totalAmount = o.TotalAmount,
            paidAmount = o.PaidAmount,
            currency = o.Currency,
            wmsOutboundOrderId = o.WmsOutboundOrderId,
            shippedAt = o.ShippedAt,
            createdBy = o.CreatedBy,
            items = o.Items.Where(i => !i.IsGift).Select(i => new
            {
                skuCode = i.ChannelSkuCode,
                plmProductId = i.PlmProductId,
                productName = i.ProductName,
                quantity = i.Quantity,
                unitPrice = i.UnitPrice,
            }).ToList(),
        }).ToList();

        return Ok(new { code = 200, msg = "ok", data });
    }
}
