using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// YE-35 ABC 循环盘点与差异闭环（蔡明）：
/// 按 ABC 分类频率推送盘点任务（A 类每天 / B 类每周 / C 类每月），差异不过夜。
/// 差异必须选择原因并关联单据/操作人，确认后生成库存调整单，过账才动库存（逐笔留流水），当日复核闭环。
/// 连续差异（同一物料多次盘点出现差异）输出预警，供调取出入库与扫码日志定位根因。
/// </summary>
public class CycleCountService(WmsDbContext db, StockLedgerService ledger)
{
    private static readonly HashSet<string> ValidDiffReasons =
    [
        "missed_outbound", "wrong_issue", "return_not_posted", "receiving_error", "other",
    ];

    // ── 任务生成与查询 ───────────────────────────────────────

    /// <summary>按 ABC 分类生成循环盘点任务：抽取该分类库位上的全部库存行作为盘点明细。</summary>
    public async Task<(WmsCycleCount? Count, string? Error)> GenerateAsync(GenerateCountRequest req, long userId)
    {
        var abc = req.AbcClass?.Trim().ToUpperInvariant() ?? "";
        if (abc is not ("A" or "B" or "C")) return (null, "ABC 分类必须为 A/B/C");
        var warehouse = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseId == req.WarehouseId);
        if (warehouse is null) return (null, "仓库不存在");

        var locationIds = await db.Locations
            .Where(x => x.WarehouseId == req.WarehouseId && x.AbcClass == abc)
            .Select(x => x.LocationId).ToListAsync();
        if (locationIds.Count == 0) return (null, $"该仓库没有 {abc} 类库位，无法生成盘点任务");

        var invs = await db.Inventories.AsNoTracking()
            .Where(x => x.WarehouseId == req.WarehouseId && x.LocationId != null
                        && locationIds.Contains(x.LocationId!.Value) && x.Quantity > 0)
            .ToListAsync();
        if (invs.Count == 0) return (null, $"{abc} 类库位上没有库存，无需盘点");

        var count = new WmsCycleCount
        {
            CountNo = $"CC-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            WarehouseId = req.WarehouseId,
            AbcClass = abc,
            FrequencyDays = DemoCompanyProfile.ProductionWarehouse.CycleFrequencyDays(abc),
            DueDate = req.DueDate ?? DateTime.UtcNow.Date,
            Status = "open",
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            Remark = req.Remark,
        };
        var locs = await db.Locations.AsNoTracking()
            .Where(x => locationIds.Contains(x.LocationId))
            .ToDictionaryAsync(x => x.LocationId, x => x.LocationCode);
        foreach (var group in invs.GroupBy(x => (x.LocationId, Code: KittingService.ResolveCode(x)))
                     .OrderBy(g => g.Key.LocationId).ThenBy(g => g.Key.Code))
        {
            var first = group.First();
            count.Items.Add(new WmsCycleCountItem
            {
                LocationId = group.Key.LocationId!.Value,
                LocationCode = locs.GetValueOrDefault(group.Key.LocationId.Value, ""),
                PlmProductId = first.PlmProductId,
                ProductCode = group.Key.Code,
                ProductName = first.ProductName,
                Unit = first.Unit,
                BookQty = group.Sum(x => x.Quantity),
                ActualQty = 0,
                DiffQty = 0,
            });
        }
        db.CycleCounts.Add(count);
        await db.SaveChangesAsync();
        return (count, null);
    }

    public async Task<object> GetListAsync(long? warehouseId, string? status)
    {
        var q = db.CycleCounts.Include(x => x.Items).AsQueryable();
        if (warehouseId.HasValue) q = q.Where(x => x.WarehouseId == warehouseId.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.CountId).Take(200).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<WmsCycleCount?> GetAsync(long countId) =>
        await db.CycleCounts.Include(x => x.Items).FirstOrDefaultAsync(x => x.CountId == countId);

    // ── 录入实盘 ─────────────────────────────────────────────

    /// <summary>录入实盘数量：全部明细必须清点；有差异转 diff_pending，无差异直接闭环。</summary>
    public async Task<(WmsCycleCount? Count, string? Error)> SubmitCountAsync(
        long countId, List<CountItemInput> inputs, long userId)
    {
        var count = await db.CycleCounts.Include(x => x.Items).FirstOrDefaultAsync(x => x.CountId == countId);
        if (count is null) return (null, "盘点任务不存在");
        if (count.Status is not ("open" or "counting")) return (null, $"盘点状态 {count.Status}，不能录入");

        var map = (inputs ?? []).ToDictionary(x => x.ItemId, x => x.ActualQty);
        var uncounted = count.Items.Where(x => !map.ContainsKey(x.ItemId)).ToList();
        if (uncounted.Count > 0)
            return (null, $"尚有 {uncounted.Count} 条明细未清点（{string.Join("、", uncounted.Select(x => x.LocationCode + "/" + x.ProductCode))}）");

        foreach (var item in count.Items)
        {
            var actual = map[item.ItemId];
            if (actual < 0) return (null, $"明细 {item.ItemId} 实盘数量不能为负");
            item.ActualQty = actual;
            item.DiffQty = actual - item.BookQty;
            item.CountedBy = userId;
            item.CountedAt = DateTime.UtcNow;
        }
        if (count.Items.Any(x => x.DiffQty != 0))
        {
            count.Status = "diff_pending";
        }
        else
        {
            count.Status = "closed";
            count.ClosedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
        return (count, null);
    }

    // ── 差异确认 → 调整单 ────────────────────────────────────

    /// <summary>
    /// 差异确认：每条差异行必须选择原因（可关联单据号），操作人即确认人。
    /// 确认后生成 pending 调整单（有符号差异），过账才动库存。
    /// </summary>
    public async Task<(WmsCycleCount? Count, WmsStockAdjust? Adjust, string? Error)> ConfirmDiffAsync(
        long countId, List<DiffReasonInput> inputs, long userId)
    {
        var count = await db.CycleCounts.Include(x => x.Items).FirstOrDefaultAsync(x => x.CountId == countId);
        if (count is null) return (null, null, "盘点任务不存在");
        if (count.Status != "diff_pending") return (null, null, $"盘点状态 {count.Status}，不能确认差异");

        var map = (inputs ?? []).ToDictionary(x => x.ItemId, x => x);
        foreach (var item in count.Items.Where(x => x.DiffQty != 0))
        {
            var input = map.GetValueOrDefault(item.ItemId);
            var reason = input?.DiffReason?.Trim();
            if (string.IsNullOrWhiteSpace(reason) || !ValidDiffReasons.Contains(reason))
                return (null, null, $"明细 {item.LocationCode}/{item.ProductCode} 差异 {item.DiffQty} 必须选择有效原因（{string.Join("/", ValidDiffReasons)}）");
            item.DiffReason = reason;
            item.RefDocNo = input?.RefDocNo?.Trim();
            item.CountedBy ??= userId;
        }

        var adjust = new WmsStockAdjust
        {
            AdjustNo = $"ADJ-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            WarehouseId = count.WarehouseId,
            SourceType = "cycle_count",
            SourceRefNo = count.CountNo,
            Status = "pending",
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            Remark = $"循环盘点差异调整 {count.CountNo}",
        };
        foreach (var item in count.Items.Where(x => x.DiffQty != 0))
        {
            adjust.Items.Add(new WmsStockAdjustItem
            {
                LocationId = item.LocationId,
                PlmProductId = item.PlmProductId,
                ProductCode = item.ProductCode,
                ProductName = item.ProductName,
                Unit = item.Unit,
                DiffQty = item.DiffQty,
                Reason = item.DiffReason,
                RefDocNo = item.RefDocNo,
            });
        }
        db.StockAdjusts.Add(adjust);
        await db.SaveChangesAsync();
        foreach (var item in count.Items.Where(x => x.DiffQty != 0))
            item.AdjustId = adjust.AdjustId;
        await db.SaveChangesAsync();
        return (count, adjust, null);
    }

    // ── 调整单过账（当日闭环）────────────────────────────────

    public async Task<object> GetAdjustsAsync(long? warehouseId, string? status)
    {
        var q = db.StockAdjusts.Include(x => x.Items).AsQueryable();
        if (warehouseId.HasValue) q = q.Where(x => x.WarehouseId == warehouseId.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.AdjustId).Take(200).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<WmsStockAdjust?> GetAdjustAsync(long adjustId) =>
        await db.StockAdjusts.Include(x => x.Items).FirstOrDefaultAsync(x => x.AdjustId == adjustId);

    /// <summary>调整单过账：逐笔经流水账增减库存；来源盘点任务同步闭环（差异不过夜）。</summary>
    public async Task<(WmsStockAdjust? Adjust, string? Error)> ApplyAdjustAsync(long adjustId, long userId)
    {
        var adjust = await db.StockAdjusts.Include(x => x.Items).FirstOrDefaultAsync(x => x.AdjustId == adjustId);
        if (adjust is null) return (null, "调整单不存在");
        if (adjust.Status != "pending") return (null, $"调整单状态 {adjust.Status}，不能过账");

        foreach (var item in adjust.Items)
        {
            if (item.DiffQty == 0) continue;
            var inv = await ledger.FindByDimensionsAsync(adjust.WarehouseId, item.PlmProductId, item.ProductName,
                StockStatuses.Available, CustomsStatuses.None, item.LocationId, createIfMissing: true,
                productCode: item.ProductCode, unit: item.Unit);
            if (inv is null) return (null, "库存行定位失败");
            var (_, err) = await ledger.AdjustAsync(inv, item.DiffQty, "STOCK_ADJUST", adjust.AdjustNo,
                item.DiffQty > 0 ? "in" : "out", userId,
                $"盘点差异调整 {item.Reason}" + (string.IsNullOrWhiteSpace(item.RefDocNo) ? "" : $"（关联 {item.RefDocNo}）"));
            if (err is not null) return (null, err);
        }

        adjust.Status = "applied";
        adjust.AppliedBy = userId;
        adjust.AppliedAt = DateTime.UtcNow;

        if (adjust.SourceType == "cycle_count" && !string.IsNullOrWhiteSpace(adjust.SourceRefNo))
        {
            var count = await db.CycleCounts.FirstOrDefaultAsync(x => x.CountNo == adjust.SourceRefNo);
            if (count is not null && count.Status == "diff_pending")
            {
                count.Status = "closed";
                count.ClosedAt = DateTime.UtcNow;
            }
        }
        await db.SaveChangesAsync();
        return (adjust, null);
    }

    // ── 连续差异预警 ─────────────────────────────────────────

    /// <summary>
    /// 连续差异预警：近 N 天同一物料在 ≥2 次盘点中出现差异 → 输出预警，
    /// 供调取出入库流水与扫码日志定位根因（看板异常区展示）。
    /// </summary>
    public async Task<object> RepeatDiffAlertsAsync(long? warehouseId, int days = 30)
    {
        var since = DateTime.UtcNow.AddDays(-days);
        var q = db.CycleCountItems.AsNoTracking()
            .Where(x => x.DiffQty != 0 && x.Count != null && x.Count.CreatedAt >= since);
        if (warehouseId.HasValue) q = q.Where(x => x.Count!.WarehouseId == warehouseId.Value);
        var items = await q.ToListAsync();
        var alerts = items
            .GroupBy(x => x.ProductCode ?? x.ProductName)
            .Where(g => g.Select(x => x.CountId).Distinct().Count() >= 2)
            .Select(g => new
            {
                productCode = g.Key,
                productName = g.First().ProductName,
                occurrences = g.Select(x => x.CountId).Distinct().Count(),
                lastDiffQty = g.OrderByDescending(x => x.CountId).First().DiffQty,
                totalDiffQty = g.Sum(x => x.DiffQty),
                countIds = g.Select(x => x.CountId).Distinct().OrderBy(x => x).ToList(),
            })
            .OrderByDescending(x => x.occurrences)
            .ToList();
        return new { rows = alerts, total = alerts.Count, days };
    }
}

public sealed record GenerateCountRequest(
    long WarehouseId, string AbcClass, DateTime? DueDate = null, string? Remark = null);

public sealed record CountItemInput(long ItemId, decimal ActualQty);

public sealed record DiffReasonInput(long ItemId, string DiffReason, string? RefDocNo = null);