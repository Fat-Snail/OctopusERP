using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// OMS 已将订单支付并下推仓储。本服务把 OMS 订单转换为待出库单；
/// 以 OmsOrderId 幂等，确保 OMS 在响应丢失后可以安全重试。
/// </summary>
public class OmsOutboundIntakeService(WmsDbContext db, OutboundService outbound)
{
    public async Task<(WmsOutboundOrder? Order, string? Error)> IntakeAsync(OmsOutboundRequest req)
    {
        if (req.OmsOrderId <= 0) return (null, "OMS 订单 ID 必须大于 0");
        if (string.IsNullOrWhiteSpace(req.OrderNo)) return (null, "OMS 订单号不能为空");
        if (req.Items is null || req.Items.Length == 0) return (null, "出库明细不能为空");

        var existing = await db.OutboundOrders
            .FirstOrDefaultAsync(x => x.OmsOrderId == req.OmsOrderId);
        if (existing is not null) return (existing, null);

        WmsWarehouse? warehouse;
        if (!string.IsNullOrWhiteSpace(req.WarehouseCode))
        {
            var warehouseCode = req.WarehouseCode.Trim();
            warehouse = await db.Warehouses.FirstOrDefaultAsync(x =>
                x.WarehouseCode == warehouseCode && x.Status == "active");
            if (warehouse is null) return (null, $"仓库 {warehouseCode} 不存在或未启用");
        }
        else
        {
            // 未启用 OMS 分配规则的历史订单：沿用 WMS 默认仓，保证仍可人工履约。
            warehouse = await db.Warehouses.Where(x => x.Status == "active")
                .OrderBy(x => x.WarehouseId).FirstOrDefaultAsync();
            if (warehouse is null) return (null, "WMS 没有可用仓库");
        }

        var invalid = req.Items.FirstOrDefault(x => x.PlmProductId <= 0 || x.Quantity <= 0);
        if (invalid is not null)
            return (null, $"明细商品 {invalid.ProductName} 的 PLM 商品或数量无效");

        var order = new WmsOutboundOrder
        {
            OutboundType = "sales",
            WarehouseId = warehouse.WarehouseId,
            OmsOrderId = req.OmsOrderId,
            PlatformOrderNo = req.OrderNo,
            Recipient = req.Recipient,
            ShipAddress = req.ShipAddress,
            DestinationCountry = req.DestinationCountry,
            CurrencyCode = req.CurrencyCode,
            StockType = StockTypes.Normalize(req.StockType),
            Remark = req.Remark,
            CreatedBy = req.CreatedBy > 0 ? req.CreatedBy : 1,
            Items = req.Items.Select(x => new WmsOutboundItem
            {
                PlmProductId = x.PlmProductId,
                ProductName = string.IsNullOrWhiteSpace(x.ProductName) ? $"PLM-{x.PlmProductId}" : x.ProductName,
                Spec = x.Spec,
                RequestedQty = x.Quantity,
            }).ToList(),
        };

        return (await outbound.CreateAsync(order, order.CreatedBy), null);
    }
}

public record OmsOutboundRequest(
    long OmsOrderId,
    string OrderNo,
    string? WarehouseCode,
    string? Recipient,
    string? ShipAddress,
    string? DestinationCountry,
    string? CurrencyCode,
    string? StockType,
    string? Remark,
    long CreatedBy,
    OmsOutboundItemRequest[] Items);

public record OmsOutboundItemRequest(
    long PlmProductId,
    string? ProductName,
    string? Spec,
    decimal Quantity);
