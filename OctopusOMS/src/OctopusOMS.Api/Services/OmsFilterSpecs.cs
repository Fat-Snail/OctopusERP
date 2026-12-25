using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>OMS 订单列表自定义筛选允许字段（白名单，与前端 omsFilterFields.ts 对齐）。</summary>
public static class OmsFilterSpecs
{
    public static IReadOnlyList<FilterFieldSpec> Orders =>
    [
        new("orderNo", FilterValueKind.String, nameof(OmsOrder.OrderNo)),
        new("platformOrderNo", FilterValueKind.String, nameof(OmsOrder.PlatformOrderNo)),
        new("customerName", FilterValueKind.String, nameof(OmsOrder.CustomerName)),
        new("customerPhone", FilterValueKind.String, nameof(OmsOrder.CustomerPhone)),
        new("status", FilterValueKind.String, nameof(OmsOrder.Status)),
        new("orderType", FilterValueKind.String, nameof(OmsOrder.OrderType)),
        new("currency", FilterValueKind.String, nameof(OmsOrder.Currency)),
        new("destinationCountry", FilterValueKind.String, nameof(OmsOrder.DestinationCountry)),
        new("warehouseCode", FilterValueKind.String, nameof(OmsOrder.WarehouseCode)),
        new("carrier", FilterValueKind.String, nameof(OmsOrder.Carrier)),
        new("trackingStatus", FilterValueKind.String, nameof(OmsOrder.TrackingStatus)),
        new("shopId", FilterValueKind.Long, nameof(OmsOrder.ShopId)),
        new("channelId", FilterValueKind.Long, nameof(OmsOrder.ChannelId)),
        new("totalAmount", FilterValueKind.Decimal, nameof(OmsOrder.TotalAmount)),
        new("paidAmount", FilterValueKind.Decimal, nameof(OmsOrder.PaidAmount)),
        new("orderDate", FilterValueKind.Date, nameof(OmsOrder.OrderDate)),
        new("createdAt", FilterValueKind.Date, nameof(OmsOrder.CreatedAt)),
        new("paidAt", FilterValueKind.Date, nameof(OmsOrder.PaidAt)),
        new("shippedAt", FilterValueKind.Date, nameof(OmsOrder.ShippedAt)),
    ];
}
