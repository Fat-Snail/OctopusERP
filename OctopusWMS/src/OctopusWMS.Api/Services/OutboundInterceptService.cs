using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

/// <summary>
/// CB-24 出库前拦截 / 合拆单：
/// - 取消、改址、拦截（hold/release）仅作用于 pending/held 单，shipped 拒绝；
/// - 合单/拆单生成新出库单并写血缘（MergedFromOutboundId / SplitGroup）。
/// 每次操作写 WmsOutboundIntercept 流水，可审计追溯。
/// </summary>
public class OutboundInterceptService(WmsDbContext db, OutboundCustomsInfoService customsInfo)
{
    public async Task<object> GetInterceptsAsync(long? outboundId)
    {
        var q = db.OutboundIntercepts.AsQueryable();
        if (outboundId.HasValue) q = q.Where(x => x.OutboundId == outboundId);
        var rows = await q.OrderByDescending(x => x.InterceptId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsOutboundOrder? Order, string? Error)> HoldAsync(long id, string reason, long userId)
    {
        if (string.IsNullOrWhiteSpace(reason)) return (null, "拦截原因不能为空");
        var order = await db.OutboundOrders.FindAsync(id);
        if (order is null) return (null, "出库单不存在");
        if (order.Status is not ("pending" or "held")) return (null, "仅待出库/已拦截单可操作");
        order.HoldStatus = "held";
        order.HoldReason = reason;
        order.HoldAt = DateTime.UtcNow;
        await LogAsync(id, "hold", new { reason }, userId);
        await db.SaveChangesAsync();
        return (order, null);
    }

    public async Task<(WmsOutboundOrder? Order, string? Error)> ReleaseAsync(long id, long userId)
    {
        var order = await db.OutboundOrders.FindAsync(id);
        if (order is null) return (null, "出库单不存在");
        if (order.HoldStatus != "held") return (null, "出库单未处于拦截状态");
        order.HoldStatus = "none";
        order.HoldReason = null;
        order.HoldAt = null;
        await LogAsync(id, "release", new { }, userId);
        await db.SaveChangesAsync();
        return (order, null);
    }

    public async Task<(WmsOutboundOrder? Order, string? Error)> CancelAsync(long id, string reason, long userId)
    {
        if (string.IsNullOrWhiteSpace(reason)) return (null, "取消原因不能为空");
        var order = await db.OutboundOrders.FindAsync(id);
        if (order is null) return (null, "出库单不存在");
        if (order.Status is not ("pending" or "held")) return (null, "仅待出库/已拦截单可取消");
        order.Status = "cancelled";
        order.HoldStatus = "none";
        await LogAsync(id, "cancel", new { reason }, userId);
        await db.SaveChangesAsync();
        return (order, null);
    }

    public async Task<(WmsOutboundOrder? Order, string? Error)> ChangeAddressAsync(long id, string newAddress, long userId)
    {
        if (string.IsNullOrWhiteSpace(newAddress)) return (null, "新地址不能为空");
        var order = await db.OutboundOrders.FindAsync(id);
        if (order is null) return (null, "出库单不存在");
        if (order.Status is not ("pending" or "held")) return (null, "仅待出库/已拦截单可改址");
        order.OriginalShipAddress ??= order.ShipAddress;
        order.ShipAddress = newAddress;
        order.AddressChangeJson = JsonSerializer.Serialize(new { from = order.OriginalShipAddress, to = newAddress, at = DateTime.UtcNow });
        await LogAsync(id, "address_change", new { from = order.OriginalShipAddress, to = newAddress }, userId);
        await db.SaveChangesAsync();
        return (order, null);
    }

    /// <summary>合单：把多张待出库单合并为一张新单，原单标记 cancelled 并记录血缘。</summary>
    public async Task<(WmsOutboundOrder? Order, string? Error)> MergeAsync(long[] ids, long userId)
    {
        if (ids.Length < 2) return (null, "合单至少需要两张出库单");
        var orders = await db.OutboundOrders.Include(x => x.Items)
            .Where(x => ids.Contains(x.OutboundId)).ToListAsync();
        if (orders.Count != ids.Length) return (null, "部分出库单不存在");
        if (orders.Any(x => x.Status != "pending" || x.HoldStatus == "held")) return (null, "仅未拦截的待出库单可合单");
        if (orders.Select(x => x.WarehouseId).Distinct().Count() != 1
            || orders.Select(x => x.StockType).Distinct().Count() != 1)
            return (null, "合单要求同仓、同库存属性");
        // 阶段 2 收尾：跨境字段统一走外挂服务批量读取（外挂优先、回退主表）
        var customsMap = await customsInfo.GetForOrdersAsync(orders);
        // FIX-07：DDP / DDU 税费口径不同，禁止混装合单。
        if (orders.Select(x => Incoterms.Normalize(customsMap[x.OutboundId].Incoterm)).Distinct().Count() != 1)
            return (null, "合单要求相同贸易术语（DDP / DDU）");

        var first = orders.OrderBy(x => x.OutboundId).First();
        var firstCustoms = customsMap[first.OutboundId];
        var group = $"MERGE-{Guid.NewGuid():N}";
        var merged = new WmsOutboundOrder
        {
            OutboundCode = $"OUT-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}",
            OutboundType = first.OutboundType, WarehouseId = first.WarehouseId,
            StockType = first.StockType, Status = "pending",
            Recipient = first.Recipient, ShipAddress = first.ShipAddress,
            DestinationCountry = firstCustoms.DestinationCountry, CurrencyCode = firstCustoms.CurrencyCode,
            Incoterm = Incoterms.Normalize(firstCustoms.Incoterm),
            MergedFromOutboundId = first.OutboundId, SplitGroup = group,
            ParcelCount = 1, CreatedBy = userId, CreatedAt = DateTime.UtcNow,
        };
        db.OutboundOrders.Add(merged);
        await db.SaveChangesAsync();
        foreach (var src in orders)
        {
            foreach (var item in src.Items)
                db.OutboundItems.Add(new WmsOutboundItem
                {
                    OutboundId = merged.OutboundId, PlmProductId = item.PlmProductId,
                    ProductName = item.ProductName, Spec = item.Spec, Unit = item.Unit,
                    RequestedQty = item.RequestedQty,
                });
            src.Status = "cancelled";
            src.SplitGroup = group;
            await LogAsync(src.OutboundId, "cancel", new { reason = "合单并入", mergedOutboundId = merged.OutboundId }, userId);
        }
        await db.SaveChangesAsync();
        return (merged, null);
    }

    /// <summary>拆单：把一张待出库单的明细按比例拆成两张新单，原单取消。</summary>
    public async Task<(List<WmsOutboundOrder>? Orders, string? Error)> SplitAsync(long id, long userId)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OutboundId == id);
        if (order is null) return (null, "出库单不存在");
        if (order.Status != "pending" || order.HoldStatus == "held") return (null, "仅未拦截的待出库单可拆单");
        if (order.Items.Count < 2) return (null, "拆单要求至少两条明细（按明细拆分）");

        var group = $"SPLIT-{Guid.NewGuid():N}";
        var created = new List<WmsOutboundOrder>();
        // 阶段 2 收尾：跨境字段统一走外挂服务读取（外挂优先、回退主表）
        var customs = await customsInfo.GetForOrderAsync(order);
        foreach (var item in order.Items)
        {
            var child = new WmsOutboundOrder
            {
                OutboundCode = $"OUT-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}",
                OutboundType = order.OutboundType, WarehouseId = order.WarehouseId,
                StockType = order.StockType, Status = "pending",
                Recipient = order.Recipient, ShipAddress = order.ShipAddress,
                DestinationCountry = customs.DestinationCountry, CurrencyCode = customs.CurrencyCode,
                Incoterm = Incoterms.Normalize(customs.Incoterm),
                SplitGroup = group, ParcelCount = 1, CreatedBy = userId, CreatedAt = DateTime.UtcNow,
            };
            db.OutboundOrders.Add(child);
            await db.SaveChangesAsync();
            db.OutboundItems.Add(new WmsOutboundItem
            {
                OutboundId = child.OutboundId, PlmProductId = item.PlmProductId,
                ProductName = item.ProductName, Spec = item.Spec, Unit = item.Unit,
                RequestedQty = item.RequestedQty,
            });
            created.Add(child);
        }
        order.Status = "cancelled";
        order.SplitGroup = group;
        await LogAsync(order.OutboundId, "cancel", new { reason = "拆单", splitGroup = group }, userId);
        await db.SaveChangesAsync();
        return (created, null);
    }

    private async Task LogAsync(long outboundId, string type, object payload, long userId)
    {
        db.OutboundIntercepts.Add(new WmsOutboundIntercept
        {
            OutboundId = outboundId, Type = type,
            PayloadJson = JsonSerializer.Serialize(payload),
            Status = "applied", OperatorId = userId, CreatedAt = DateTime.UtcNow,
        });
        await Task.CompletedTask;
    }
}
