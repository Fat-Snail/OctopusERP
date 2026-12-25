using Microsoft.EntityFrameworkCore;
using OctopusCommon.Services;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public class StocktakeService(WmsDbContext db, StockLedgerService ledger, UmcUserService umc)
{
    public async Task<object> GetListAsync(long? warehouseId, string? status, int pageNum, int pageSize, string? stockType = null, string? rules = null)
    {
        var q = db.Stocktakes.AsQueryable();
        if (warehouseId.HasValue) q = q.Where(x => x.WarehouseId == warehouseId.Value);
        if (!string.IsNullOrWhiteSpace(stockType))
            q = q.Where(x => x.StockType == StockTypes.Normalize(stockType));
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);

        q = WmsFilterSpecs.Apply(q, rules);
        var total = await q.CountAsync();
        var list = await q.OrderByDescending(x => x.CreatedAt).Skip((pageNum - 1) * pageSize).Take(pageSize).ToListAsync();
        await umc.FillOperatorsAsync(list);
        return new { rows = list, total };
    }

    public async Task<WmsStocktake?> GetByIdAsync(long id)
    {
        var task = await db.Stocktakes.Include(x => x.Items).Include(x => x.Warehouse).FirstOrDefaultAsync(x => x.StocktakeId == id);
        if (task is not null) await umc.FillOperatorsAsync([task]);
        return task;
    }

    public async Task<WmsStocktake> CreateAsync(long warehouseId, string? remark, long userId, string? stockType = null)
    {
        var type = StockTypes.Normalize(stockType);
        // 阶段 3.4：库存表 StockType 已不可入查询，按单值派生的双维度筛选盘点范围。
        var (takeQuality, takeCustoms) = StockDimensionMapper.FromStockType(type);
        var inventories = await db.Inventories.Where(x => x.WarehouseId == warehouseId
            && x.StockStatus == takeQuality && x.CustomsStatus == takeCustoms).ToListAsync();
        var task = new WmsStocktake
        {
            StocktakeCode = $"ST-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}",
            WarehouseId = warehouseId,
            StockType = type,
            Status = "in_progress",
            Remark = remark,
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            Items = inventories.Select(inv => new WmsStocktakeItem
            {
                PlmProductId = inv.PlmProductId,
                ProductName = inv.ProductName,
                Spec = inv.Spec,
                Unit = inv.Unit,
                StockType = inv.StockType,
                BookQty = inv.Quantity,
                ActualQty = 0,
                DiffQty = 0,
            }).ToList()
        };
        db.Stocktakes.Add(task);
        await db.SaveChangesAsync();
        return task;
    }

    public async Task<WmsStocktake?> SubmitResultsAsync(long id, List<(long ItemId, decimal ActualQty)> results)
    {
        var task = await db.Stocktakes.Include(x => x.Items).FirstOrDefaultAsync(x => x.StocktakeId == id);
        if (task is null || task.Status != "in_progress") return null;

        foreach (var (itemId, actualQty) in results)
        {
            var item = task.Items.FirstOrDefault(i => i.ItemId == itemId);
            if (item is null) continue;
            item.ActualQty = actualQty;
            item.DiffQty = actualQty - item.BookQty;
        }

        task.Status = "completed";
        task.CompletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return task;
    }

    /// <summary>CB-14：盘点差异过账，只调整本盘点单的库存属性并留流水账。</summary>
    public async Task<(WmsStocktake? Task, string? Error)> ApplyDiffAsync(long id, long userId)
    {
        var task = await db.Stocktakes.Include(x => x.Items).FirstOrDefaultAsync(x => x.StocktakeId == id);
        if (task is null) return (null, "盘点任务不存在");
        if (task.Status != "completed") return (null, "仅已完成的盘点可过账");

        foreach (var item in task.Items)
        {
            if (item.DiffQty == 0) continue;
            var inv = await ledger.FindAsync(task.WarehouseId, item.PlmProductId, item.ProductName,
                item.StockType ?? task.StockType);
            if (inv is null) continue;
            var (_, error) = await ledger.AdjustAsync(inv, item.DiffQty, "STOCKTAKE", task.StocktakeCode,
                item.DiffQty >= 0 ? "in" : "out", userId, $"盘点差异 {item.DiffQty}");
            if (error is not null) return (null, error);
        }
        task.Status = "applied";
        await db.SaveChangesAsync();
        return (task, null);
    }
}
