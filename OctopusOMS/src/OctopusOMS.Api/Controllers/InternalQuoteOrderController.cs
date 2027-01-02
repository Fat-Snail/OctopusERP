using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusOMS.Api.Services;

namespace OctopusOMS.Api.Controllers;

/// <summary>
/// P3：CRM 报价转订单的内部通道（非浏览器）。
/// 鉴权：X-Internal-Secret: {InternalApi:SharedSecret}。
/// 定价锁定由 CRM 侧保证；本接口只接收已确认的价格快照，不重新取价。
/// </summary>
[ApiController]
[Route("api/internal/quote-order")]
public class InternalQuoteOrderController(
    OrderService orderService, IConfiguration config, IHostEnvironment env) : ControllerBase
{
    private string? SharedSecret => InternalApiSecret.Resolve(config, env);
    private bool Authorized() =>
        SharedSecret is not null
        && InternalApiSecret.Matches(Request.Headers["X-Internal-Secret"].FirstOrDefault(), SharedSecret);

    [HttpPost]
    [AllowAnonymous]
    public async Task<IActionResult> CreateFromQuote([FromBody] QuoteOrderRequest req)
    {
        if (SharedSecret is null) return StatusCode(403, new { code = 403, msg = "内部接口未配置" });
        if (!Authorized()) return Unauthorized(new { code = 401, msg = "无权访问" });
        if (req.ShopId <= 0) return Ok(new { code = 400, msg = "店铺 ID 必填", data = (object?)null });
        if (req.Items == null || req.Items.Count == 0)
            return Ok(new { code = 400, msg = "订单明细不能为空", data = (object?)null });

        var input = new CreateOrderInput(
            req.ShopId,
            req.ExternalOrderNo,
            req.CustomerName,
            req.CustomerPhone,
            req.ShipAddress,
            req.OrderDate,
            req.Items.Select(x => new CreateOrderItemInput(
                x.ChannelSkuCode, x.ProductName, x.Spec, x.Quantity, x.UnitPrice, x.PlmProductId)).ToList());

        var (order, error) = await orderService.CreateAsync(input, req.CreatedBy);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "订单已创建", data = new { orderId = order!.OrderId, orderNo = order.OrderNo } });
    }
}

public record QuoteOrderRequest(
    long ShopId,
    string? ExternalOrderNo,
    string? CustomerName,
    string? CustomerPhone,
    string? ShipAddress,
    DateTime? OrderDate,
    long CreatedBy,
    List<QuoteOrderItem> Items);

public record QuoteOrderItem(
    string ChannelSkuCode, string ProductName, string? Spec, decimal Quantity, decimal UnitPrice,
    long? PlmProductId = null);
