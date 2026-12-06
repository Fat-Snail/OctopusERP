using Microsoft.EntityFrameworkCore;
using OctopusCommon.Services;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public class InboundService(WmsDbContext db, StockLedgerService ledger, UmcUserService umc)
{
    public async Task<object> GetListAsync(string? status, int pageNum, int pageSize)
    {
        var q = db.InboundOrders.Include(x => x.Items).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(x => x.Status == status);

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

    public async Task<WmsInboundOrder?> ReceiveAsync(long id, List<(long ItemId, decimal ReceivedQty, long? LocationId)> receipts, long userId = 1)
    {
        var order = await db.InboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.InboundId == id);
        if (order is null || order.Status == "completed") return null;

        foreach (var (itemId, qty, locId) in receipts)
        {
            var item = order.Items.FirstOrDefault(i => i.ItemId == itemId);
            if (item is null) continue;
            item.ReceivedQty = qty;
            item.LocationId = locId;

            // CB-11：按入库单的库存属性过账，保税/完税绝不合并，并留流水账
            var inv = await ledger.FindAsync(order.WarehouseId, item.PlmProductId, item.ProductName,
                order.StockType, locId, createIfMissing: true, spec: item.Spec, unit: item.Unit);
            if (inv is null) continue; // 非法 StockType，不予过账
            var (_, error) = await ledger.AdjustAsync(inv, qty, "INBOUND", order.InboundCode, "in", userId);
            if (error is not null) continue;
        }

        order.Status = "completed";
        order.ReceivedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return order;
    }
}
