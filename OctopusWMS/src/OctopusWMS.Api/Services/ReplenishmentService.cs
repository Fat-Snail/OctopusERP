using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

/// <summary>
/// CB-15 海外仓调拨与补货建议：按「日均销量 × 提前期 + 安全库存 - 可售 - 在途」生成建议；
/// 销量可由调用方传入（对接 OMS 统计），未传时按安全库存兜底；一键转调拨复用三段式调拨。
/// </summary>
public class ReplenishmentService(WmsDbContext db, MovementService movements)
{
    public async Task<object> GetListAsync(string? status)
    {
        var q = db.ReplenishmentSuggestions.AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.SuggestionId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    /// <summary>按目标仓的可售/在途/安全库存生成建议；avgDailySales 为可选销量字典（key=SKU）。</summary>
    public async Task<(int Generated, List<WmsReplenishmentSuggestion> Rows)> GenerateAsync(
        int leadTimeDays, Dictionary<string, decimal>? avgDailySales, long? targetCountryWarehouseId)
    {
        leadTimeDays = Math.Clamp(leadTimeDays, 1, 365);
        // 阶段 1：目标仓选择改为「能力驱动」——显式指定优先，否则按具备补货目标能力的
        // 仓型优先级（overseas → bonded → forward）挑选，流程不再写死仓型链。
        // 新增可补货仓型只需在 WarehouseCapabilities 映射里加一行，不必改这里。
        var target = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseId == targetCountryWarehouseId);
        if (target is null)
        {
            var candidateTypes = WarehouseCapabilities.ReplenishmentTargetPriority();
            foreach (var type in candidateTypes)
            {
                target = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseType == type);
                if (target is not null) break;
            }
        }
        if (target is null) return (0, []);
        // 源仓：选同库存属性、有可售库存的另一个仓
        var sources = await db.Inventories.Include(x => x.Warehouse)
            .Where(x => x.WarehouseId != target.WarehouseId && x.Quantity > x.LockedQuantity)
            .ToListAsync();

        var created = new List<WmsReplenishmentSuggestion>();
        var targetInvs = await db.Inventories
            .Where(x => x.WarehouseId == target.WarehouseId)
            .ToListAsync();
        var targetInTransit = await db.Transfers
            .Where(x => x.ToWarehouseId == target.WarehouseId && x.Status == "in_transit")
            .ToListAsync();

        foreach (var inv in targetInvs)
        {
            var sku = inv.ProductCode ?? inv.ProductName;
            var sales = avgDailySales is not null && avgDailySales.TryGetValue(sku, out var s) ? s : 0m;
            var available = Math.Max(0, inv.Quantity - inv.LockedQuantity);
            var inTransit = targetInTransit.Where(x => x.PlmProductId == inv.PlmProductId && x.ProductName == inv.ProductName)
                .Sum(x => x.Quantity);
            var leadDemand = sales * leadTimeDays;
            var suggestionQty = Math.Max(0, leadDemand + inv.SafetyStock - available - inTransit);
            if (suggestionQty <= 0) continue;

            var source = sources.FirstOrDefault(x => x.PlmProductId == inv.PlmProductId
                && x.StockType == inv.StockType && x.ProductName == inv.ProductName)
                ?? sources.FirstOrDefault(x => x.StockType == inv.StockType);
            if (source is null) continue;
            var sourceAvailable = source.Quantity - source.LockedQuantity;
            if (sourceAvailable <= 0) continue;
            var qty = Math.Min(suggestionQty, sourceAvailable);

            var no = $"RPL-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}";
            var sug = new WmsReplenishmentSuggestion
            {
                SuggestionNo = no, PlmProductId = inv.PlmProductId, Sku = sku,
                ProductName = inv.ProductName, SourceWarehouseId = source.WarehouseId,
                TargetWarehouseId = target.WarehouseId, AvgDailySales = sales,
                LeadTimeDays = leadTimeDays, SafetyStock = inv.SafetyStock,
                AvailableQty = available, InTransitQty = inTransit, SuggestedQty = qty,
                ReasonJson = JsonSerializer.Serialize(new
                {
                    formula = "avgDailySales*leadTimeDays+safetyStock-available-inTransit",
                    leadDemand, originalSuggestion = suggestionQty, cappedBySource = qty < suggestionQty,
                }),
                Status = "draft", OwnerId = inv.OwnerId, StockType = inv.StockType,
                GeneratedAt = DateTime.UtcNow,
            };
            db.ReplenishmentSuggestions.Add(sug);
            created.Add(sug);
        }
        if (created.Count > 0) await db.SaveChangesAsync();
        return (created.Count, created);
    }

    /// <summary>一键转调拨：复用三段式调拨创建，建议单标记 converted。</summary>
    public async Task<(WmsReplenishmentSuggestion? Suggestion, string? Error)> ConvertToTransferAsync(long id, long userId)
    {
        var sug = await db.ReplenishmentSuggestions.FindAsync(id);
        if (sug is null) return (null, "建议单不存在");
        if (sug.Status != "draft") return (null, "建议单已处理");
        var transfer = await movements.CreateTransferAsync(
            sug.SourceWarehouseId, sug.TargetWarehouseId, sug.PlmProductId,
            sug.ProductName, sug.SuggestedQty, userId, $"由补货建议 {sug.SuggestionNo} 生成", sug.StockType);
        sug.Status = "converted";
        sug.TransferId = transfer.TransferId;
        await db.SaveChangesAsync();
        return (sug, null);
    }

    public async Task<bool> IgnoreAsync(long id)
    {
        var sug = await db.ReplenishmentSuggestions.FindAsync(id);
        if (sug is null || sug.Status != "draft") return false;
        sug.Status = "ignored";
        await db.SaveChangesAsync();
        return true;
    }
}
