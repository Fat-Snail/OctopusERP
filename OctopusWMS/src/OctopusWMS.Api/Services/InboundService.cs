using Microsoft.EntityFrameworkCore;
using OctopusCommon.Services;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public class InboundService(
    WmsDbContext db, StockLedgerService ledger, UmcUserService umc,
    WmsOutboxService outbox)
{
    public async Task<object> GetListAsync(string? status, int pageNum, int pageSize, string? rules = null)
    {
        var q = db.InboundOrders.Include(x => x.Items).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(x => x.Status == status);

        q = WmsFilterSpecs.Apply(q, rules);
        var total = await q.CountAsync();
        var list = await q.OrderByDescending(x => x.CreatedAt).Skip((pageNum - 1) * pageSize).Take(pageSize).ToListAsync();
        await umc.FillOperatorsAsync(list);
        return new { rows = list, total };
    }

    public async Task<WmsInboundOrder?> GetByIdAsync(long id)
    {
        var order = await db.InboundOrders.Include(x => x.Items).Include(x => x.Warehouse).FirstOrDefaultAsync(x => x.InboundId == id);
        if (order is not null) await umc.FillOperatorsAsync([order]);
        return order;
    }

    public async Task<WmsInboundOrder> CreateAsync(WmsInboundOrder req, long userId)
    {
        req.InboundCode = $"IN-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}";
        if (!StockTypes.IsValid(req.StockType)) req.StockType = StockTypes.DutyPaid;
        req.Status = "pending";
        req.CreatedBy = userId;
        req.CreatedAt = DateTime.UtcNow;
        db.InboundOrders.Add(req);
        await db.SaveChangesAsync();
        return req;
    }

    public async Task<WmsInboundOrder?> ReceiveAsync(
        long id, List<(long ItemId, decimal ReceivedQty, long? LocationId)> receipts,
        long userId = 1, decimal? receivedUnitCost = null)
    {
        var order = await db.InboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.InboundId == id);
        if (order is null || order.Status == "completed") return null;
        if (receipts.Count == 0) return null;

        // 先完整校验再写账，避免某一行超收/无效时已扣入前面行。
        foreach (var (itemId, qty, _) in receipts)
        {
            var item = order.Items.FirstOrDefault(x => x.ItemId == itemId);
            if (item is null || qty <= 0 || item.ReceivedQty + qty > item.ExpectedQty) return null;
        }

        foreach (var (itemId, qty, locId) in receipts)
        {
            var item = order.Items.FirstOrDefault(i => i.ItemId == itemId);
            if (item is null) continue;
            item.ReceivedQty += qty;
            item.LocationId = locId;

            // 采购来料先进入待检库存，只有质检放行后才能转为可售库存；
            // 生产入库/其他入库维持直接过账。
            var requiresInspection = string.Equals(order.InboundType, "purchase", StringComparison.OrdinalIgnoreCase);
            var receivingType = requiresInspection ? StockTypes.Inspect : order.StockType;
            var inv = await ledger.FindAsync(order.WarehouseId, item.PlmProductId, item.ProductName,
                receivingType, locId, createIfMissing: true, spec: item.Spec, unit: item.Unit);
            if (inv is null) continue; // 非法 StockType，不予过账
            var (_, error) = await ledger.AdjustAsync(inv, qty, "INBOUND", order.InboundCode, "in", userId,
                unitCost: requiresInspection ? item.PurchaseUnitPrice : receivedUnitCost);
            if (error is not null) continue;

            if (requiresInspection)
            {
                db.QcOrders.Add(new WmsQcOrder
                {
                    QcNo = $"IQC-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                    SourceType = "incoming",
                    SourceInboundId = order.InboundId,
                    SourceInboundItemId = item.ItemId,
                    WarehouseId = order.WarehouseId,
                    LocationId = locId,
                    PlmProductId = item.PlmProductId,
                    ProductName = item.ProductName,
                    ProductCode = inv.ProductCode,
                    Quantity = qty,
                    TargetStockType = order.StockType,
                    Status = "pending",
                    CreatedAt = DateTime.UtcNow,
                });
            }
        }

        var complete = order.Items.All(i => i.ReceivedQty >= i.ExpectedQty);
        order.Status = complete ? "completed" : "receiving";
        if (complete) order.ReceivedAt = DateTime.UtcNow;
        WmsOutboxMessage? finCallback = null;
        if (order.MesPurchaseOrderId.HasValue && order.PurchaseAmount.HasValue)
        {
            finCallback = outbox.Add("FIN", "/api/webhook/mes/purchase-received", new
            {
                mesPurchaseOrderId = order.MesPurchaseOrderId.Value,
                supplierId = order.MesSupplierId,
                supplierName = order.Supplier,
                amount = order.PurchaseAmount.Value,
                receiptStatus = order.Status,
                items = order.Items.Select(x => new
                {
                    mesPurchaseItemId = x.MesPurchaseItemId,
                    productName = x.ProductName,
                    orderedQty = x.ExpectedQty,
                    receivedQty = x.ReceivedQty,
                    unitPrice = x.PurchaseUnitPrice,
                }).ToArray(),
            });
        }
        await db.SaveChangesAsync();
        if (finCallback is not null)
            await outbox.TryDeliverAsync(finCallback);
        return order;
    }
}
