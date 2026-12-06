using Microsoft.EntityFrameworkCore;
using OctopusCommon.Services;
using OctopusWMS.Api.Persistence;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

public class OutboundService(WmsDbContext db, WebhookSender webhook, StockLedgerService ledger, UmcUserService umc)
{
    /// <summary>CB-20 申报快照：每个明细对应的 HS Code / 中英文申报名 / 申报价值。</summary>
    public record DeclareLine(long? PlmProductId, string ProductName, decimal Qty, string? HsCode, string? DeclareNameEn, decimal DeclareValue);

    /// <summary>CB-20 出库前申报校验：跨境单（有目的国）必须有申报快照且每条明细 HS Code 与申报价值齐全。</summary>
    public async Task<(bool Ok, string? Error, object? Snapshot)> ValidateDeclarationAsync(long id)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OutboundId == id);
        if (order is null) return (false, "出库单不存在", null);
        if (string.IsNullOrWhiteSpace(order.DestinationCountry)) return (true, null, null); // 国内单不校验

        var lines = new List<DeclareLine>();
        var errors = new List<string>();
        foreach (var item in order.Items)
        {
            var cp = item.PlmProductId.HasValue
                ? await db.CustomsProducts.FirstOrDefaultAsync(x => x.PlmProductId == item.PlmProductId.Value)
                : null;
            var hs = cp?.HsCode;
            var en = cp?.DeclareNameEn;
            var value = cp?.DeclareValue ?? 0m;
            if (string.IsNullOrWhiteSpace(hs)) errors.Add($"{item.ProductName} 缺 HS Code");
            if (string.IsNullOrWhiteSpace(en)) errors.Add($"{item.ProductName} 缺英文申报名");
            if (value <= 0) errors.Add($"{item.ProductName} 申报价值非正数");
            lines.Add(new DeclareLine(item.PlmProductId, item.ProductName, item.RequestedQty, hs, en, value));
        }
        if (errors.Count > 0) return (false, string.Join("；", errors), null);
        return (true, null, new { destinationCountry = order.DestinationCountry, lines });
    }

    /// <summary>CB-20 打包称重：写实重/体积/包裹数，并生成申报快照 JSON。</summary>
    public async Task<(WmsOutboundOrder? Order, string? Error)> PackAsync(
        long id, decimal weightKg, decimal volumeM3, int parcelCount)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OutboundId == id);
        if (order is null) return (null, "出库单不存在");
        if (order.Status != "pending") return (null, "仅待出库单可打包称重");
        if (weightKg <= 0 || volumeM3 < 0 || parcelCount < 1) return (null, "实重/包裹数必须为正，体积不得为负");

        var (ok, error, snapshot) = await ValidateDeclarationAsync(id);
        if (!ok) return (null, error);

        order.PackageWeight = weightKg;
        order.PackageVolume = volumeM3;
        order.ParcelCount = parcelCount;
        if (snapshot != null) order.DeclareInfoJson = JsonSerializer.Serialize(snapshot);
        await db.SaveChangesAsync();
        return (order, null);
    }

    /// <summary>CB-20 多包裹拆包：按包裹数均摊实重/体积，明细按数量分摊到各包裹。</summary>
    public async Task<object?> GetParcelsAsync(long id)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OutboundId == id);
        if (order is null || order.ParcelCount < 1) return null;
        var n = order.ParcelCount;
        var parcels = Enumerable.Range(1, n).Select(i => new
        {
            parcelNo = i,
            weightKg = Math.Round(order.PackageWeight / n, 4),
            volumeM3 = Math.Round(order.PackageVolume / n, 4),
            items = order.Items.Select(x => new
            {
                x.ProductName,
                qty = Math.Round(x.RequestedQty / n, 4),
            }).ToList(),
        }).ToList();
        return new { outboundCode = order.OutboundCode, parcelCount = n, parcels };
    }

    public async Task<object> GetListAsync(string? status, int pageNum, int pageSize)
    {
        var q = db.OutboundOrders.Include(x => x.Items).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(x => x.Status == status);

        var total = await q.CountAsync();
        var list = await q.OrderByDescending(x => x.CreatedAt).Skip((pageNum - 1) * pageSize).Take(pageSize).ToListAsync();
        await umc.FillOperatorsAsync(list);
        return new { rows = list, total };
    }

    public async Task<WmsOutboundOrder?> GetByIdAsync(long id)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).Include(x => x.Warehouse).FirstOrDefaultAsync(x => x.OutboundId == id);
        if (order is not null) await umc.FillOperatorsAsync([order]);
        return order;
    }

    public async Task<WmsOutboundOrder> CreateAsync(WmsOutboundOrder req, long userId)
    {
        req.OutboundCode = $"OUT-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}";
        if (!StockTypes.IsValid(req.StockType)) req.StockType = StockTypes.DutyPaid;
        req.Status = "pending";
        req.CreatedBy = userId;
        req.CreatedAt = DateTime.UtcNow;
        db.OutboundOrders.Add(req);
        await db.SaveChangesAsync();
        return req;
    }

    public async Task<WmsOutboundOrder?> ShipAsync(long id)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OutboundId == id);
        if (order is null || order.Status != "pending") return null;
        // CB-24：被拦截的出库单禁止发货（需先 release）
        if (order.HoldStatus == "held") return null;

        // CB-20 验收：跨境单缺 HS Code / 申报价值不得出库。
        if (!string.IsNullOrWhiteSpace(order.DestinationCountry))
        {
            var (ok, _, _) = await ValidateDeclarationAsync(id);
            if (!ok) return null;
        }

        foreach (var item in order.Items)
        {
            // P11 FEFO + CB-11 分账：只消耗同仓、同库存属性、同商品的库存
            var stockType = StockTypes.Normalize(order.StockType);
            var invs = await db.Inventories
                .Where(x => x.WarehouseId == order.WarehouseId && x.StockType == stockType
                    && ((x.PlmProductId == item.PlmProductId && (string.IsNullOrWhiteSpace(item.ProductName) || x.ProductName == item.ProductName))
                        || (x.PlmProductId == null && x.ProductName == item.ProductName)))
                .ToListAsync();

            if (invs.Count == 0) continue;

            var batchById = invs.Where(x => x.BatchId.HasValue).Select(x => x.BatchId!.Value).Distinct().ToArray();
            var batches = batchById.Length == 0
                ? new Dictionary<long, DateTime?>()
                : await db.Batches
                    .Where(b => batchById.Contains(b.BatchId))
                    .ToDictionaryAsync(b => b.BatchId, b => b.ExpireDate);

            var ordered = invs
                .OrderBy(x => x.BatchId.HasValue && batches.TryGetValue(x.BatchId.Value, out var d) && d.HasValue
                    ? d.Value : DateTime.MaxValue)
                .ToList();

            var remaining = item.RequestedQty;
            foreach (var inv in ordered)
            {
                if (remaining <= 0) break;
                var take = Math.Min(inv.Quantity, remaining);
                var (_, error) = await ledger.AdjustAsync(inv, -take, "OUTBOUND", order.OutboundCode, "out", order.CreatedBy);
                if (error is not null) continue;
                remaining -= take;
            }
            item.ShippedQty = item.RequestedQty - remaining;
        }

        order.Status = "shipped";
        order.ShippedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        if (order.CrmContractId.HasValue)
        {
            webhook.PostToCrm("/api/webhook/ship-confirm", new
            {
                CrmContractId = order.CrmContractId.Value,
                ShippedAt = order.ShippedAt
            });
        }
        return order;
    }
}
