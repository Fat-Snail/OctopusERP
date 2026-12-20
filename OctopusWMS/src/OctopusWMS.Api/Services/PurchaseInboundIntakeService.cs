using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// 采购订单审批通过后的入库预约。只创建待收货单，不修改库存；
/// 真正收货由仓库通过 InboundService 完成，避免审批即入库。
/// </summary>
public class PurchaseInboundIntakeService(WmsDbContext db)
{
    public async Task<(WmsInboundOrder? Order, string? Error)> IntakeAsync(PurchaseInboundRequest req)
    {
        if (req.MesPurchaseOrderId <= 0) return (null, "MES 采购单 ID 必须大于 0");
        if (string.IsNullOrWhiteSpace(req.PurchaseCode)) return (null, "采购单号不能为空");
        if (req.Items is null || req.Items.Length == 0) return (null, "采购明细不能为空");
        if (req.TotalAmount < 0) return (null, "采购金额不能为负数");

        var existing = await db.InboundOrders
            .FirstOrDefaultAsync(x => x.MesPurchaseOrderId == req.MesPurchaseOrderId);
        if (existing is not null) return (existing, null);

        WmsWarehouse? warehouse;
        if (!string.IsNullOrWhiteSpace(req.WarehouseCode))
        {
            var code = req.WarehouseCode.Trim();
            warehouse = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseCode == code && x.Status == "active");
            if (warehouse is null) return (null, $"仓库 {code} 不存在或未启用");
        }
        else
        {
            warehouse = await db.Warehouses.Where(x => x.Status == "active")
                .OrderBy(x => x.WarehouseId).FirstOrDefaultAsync();
            if (warehouse is null) return (null, "WMS 没有可用仓库");
        }

        if (req.Items.Any(x => x.Quantity <= 0)) return (null, "采购数量必须大于 0");
        if (req.Items.Any(x => x.MesPurchaseItemId <= 0)) return (null, "采购明细缺少 MES 行 ID");

        var inbound = new WmsInboundOrder
        {
            InboundType = "purchase",
            WarehouseId = warehouse.WarehouseId,
            MesPurchaseOrderId = req.MesPurchaseOrderId,
            MesPurchaseCode = req.PurchaseCode,
            MesSupplierId = req.MesSupplierId,
            PurchaseAmount = req.TotalAmount,
            Supplier = req.SupplierName,
            Status = "pending",
            Remark = $"来源采购单 {req.PurchaseCode}",
            CreatedBy = req.CreatedBy > 0 ? req.CreatedBy : 1,
            Items = req.Items.Select(x => new WmsInboundItem
            {
                MesPurchaseItemId = x.MesPurchaseItemId,
                PurchaseUnitPrice = x.UnitPrice,
                PlmProductId = x.PlmProductId,
                ProductName = x.ProductName,
                Spec = x.Spec,
                Unit = x.Unit,
                ExpectedQty = x.Quantity,
                ReceivedQty = 0,
            }).ToList(),
        };
        db.InboundOrders.Add(inbound);
        await db.SaveChangesAsync();
        return (inbound, null);
    }
}

public record PurchaseInboundRequest(
    long MesPurchaseOrderId,
    string PurchaseCode,
    long? MesSupplierId,
    string? SupplierName,
    decimal TotalAmount,
    string? WarehouseCode,
    long CreatedBy,
    PurchaseInboundItemRequest[] Items);

public record PurchaseInboundItemRequest(
    long MesPurchaseItemId,
    long? PlmProductId,
    string ProductName,
    string? Spec,
    string? Unit,
    decimal Quantity,
    decimal UnitPrice);
