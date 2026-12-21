using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// YE-35 生产仓看板（蔡明）：一屏总览五大环节——
/// ① 收货上架 ② 齐套发料 ③ 线边补料 ④ 退料余料 ⑤ 循环盘点。
/// 每个环节给出待办/完成量与异常高亮（缺料、漏扫、超耗、低于触发线、差异未闭环、连续差异），
/// 附最近生产仓流水，让仓储人员对每一步都了如指掌。
/// </summary>
public class ProductionBoardService(
    WmsDbContext db,
    ProductionPickingService picking,
    LineSideService lineSide,
    CycleCountService cycleCount)
{
    private static readonly string[] ProductionRefTypes =
        ["PUTAWAY", "PROD_ISSUE", "JIT_REPLEN", "MAT_RETURN", "STOCK_ADJUST"];

    public async Task<object> GetBoardAsync(long? warehouseId)
    {
        var today = DateTime.UtcNow.Date;

        // ① 收货上架
        var putawayQ = db.PutawayTasks.AsNoTracking().Where(x => warehouseId == null || x.WarehouseId == warehouseId);
        var putawayPending = await putawayQ.CountAsync(x => x.Status == "pending");
        var putawayDoneToday = await putawayQ.CountAsync(x => x.Status == "done" && x.CompletedAt >= today);
        var putawayRows = await putawayQ.Where(x => x.Status == "pending")
            .OrderByDescending(x => x.PutawayId).Take(10).ToListAsync();

        // ② 齐套发料
        var kitting = await picking.KittingBoardAsync(warehouseId);
        var waveQ = db.PickWaves.AsNoTracking().Where(x => warehouseId == null || x.WarehouseId == warehouseId);
        var wavesActive = await waveQ.CountAsync(x => x.Status == "released" || x.Status == "picking");
        var wavesHandedToday = await waveQ.CountAsync(x => x.Status == "handed_over" && x.HandoverAt >= today);

        // ③ 线边补料（规则挂线边仓，不按主仓过滤）
        var lineSideBoard = await lineSide.GetRulesAsync(null);
        var jitQ = db.JitReplenishments.AsNoTracking();
        var jitPending = await jitQ.CountAsync(x => x.Status == "pending");
        var jitDoneToday = await jitQ.CountAsync(x => x.Status == "done" && x.DeliveredAt >= today);

        // ④ 退料余料
        var returnQ = db.MaterialReturns.Include(x => x.Items).AsNoTracking()
            .Where(x => warehouseId == null || x.WarehouseId == warehouseId);
        var returnsOpen = await returnQ.CountAsync(x => x.Status == "requested" || x.Status == "receiving");
        var returnsClosedToday = await returnQ.CountAsync(x => x.Status == "closed" && x.ClosedAt >= today);
        var overConsumptionItems = await db.MaterialReturnItems.AsNoTracking()
            .Where(x => x.OverConsumption && x.Return != null
                        && (warehouseId == null || x.Return.WarehouseId == warehouseId))
            .OrderByDescending(x => x.ItemId).Take(20).ToListAsync();
        var remnantQ = db.Remnants.AsNoTracking()
            .Where(x => x.Status == "in_stock" && (warehouseId == null || x.WarehouseId == warehouseId));
        var remnantCount = await remnantQ.CountAsync();
        var remnantQty = await remnantQ.SumAsync(x => (decimal?)x.Quantity) ?? 0m;

        // ⑤ 循环盘点
        var countQ = db.CycleCounts.AsNoTracking().Where(x => warehouseId == null || x.WarehouseId == warehouseId);
        var countsOpen = await countQ.CountAsync(x => x.Status == "open" || x.Status == "counting");
        var countsDiffPending = await countQ.CountAsync(x => x.Status == "diff_pending");
        var countsClosedToday = await countQ.CountAsync(x => x.Status == "closed" && x.ClosedAt >= today);
        var adjustPending = await db.StockAdjusts.AsNoTracking()
            .CountAsync(x => x.Status == "pending" && (warehouseId == null || x.WarehouseId == warehouseId));
        var repeatAlerts = await cycleCount.RepeatDiffAlertsAsync(warehouseId);

        // 异常高亮（看板红区）
        var exceptions = new List<object>();
        foreach (var row in ((dynamic)kitting).rows)
        {
            if (row.light != "green")
                exceptions.Add(new
                {
                    type = "kitting_shortage",
                    severity = row.light == "red" ? "high" : "medium",
                    message = $"工单 {row.workOrderCode} 齐套率 {row.kittingRate:P0}，缺料不可配料",
                    refNo = row.workOrderCode,
                });
        }
        foreach (var row in ((dynamic)lineSideBoard).rows)
        {
            if (row.belowMin)
                exceptions.Add(new
                {
                    type = "line_side_below_min",
                    severity = "high",
                    message = $"线边 {row.locationCode}/{row.materialCode} 存量 {row.currentQty} 低于触发线 {row.minQty}",
                    refNo = row.pendingJit?.jitNo,
                });
        }
        foreach (var item in overConsumptionItems)
        {
            exceptions.Add(new
            {
                type = "over_consumption",
                severity = "high",
                message = $"退料超耗：{item.MaterialCode} 差异 {item.DiffQty}{item.Unit}"
                          + (string.IsNullOrWhiteSpace(item.OverConsumptionReason) ? "，待车间说明原因" : $"，原因：{item.OverConsumptionReason}"),
                refNo = item.Return?.ReturnNo,
            });
        }
        if (countsDiffPending > 0)
            exceptions.Add(new
            {
                type = "count_diff_pending",
                severity = "high",
                message = $"{countsDiffPending} 个盘点任务差异未闭环（差异不过夜）",
                refNo = (string?)null,
            });
        foreach (var alert in ((dynamic)repeatAlerts).rows)
        {
            exceptions.Add(new
            {
                type = "repeat_diff",
                severity = "medium",
                message = $"物料 {alert.productCode} 近期 {alert.occurrences} 次盘点出现差异，请调取出入库与扫码日志定位",
                refNo = (string?)null,
            });
        }

        // 最近生产仓流水（扫码动作背后的账）
        var ledgerQ = db.BondedLedgers.AsNoTracking()
            .Where(x => ProductionRefTypes.Contains(x.RefType)
                        && (warehouseId == null || x.WarehouseId == warehouseId));
        var movements = await ledgerQ.OrderByDescending(x => x.LedgerId).Take(20)
            .Select(x => new
            {
                x.LedgerId, x.WarehouseId, x.ProductName, x.StockType,
                x.ChangeType, x.Quantity, x.BalanceAfter,
                x.RefType, x.RefNo, x.OperatorId, x.Remark, x.CreatedAt,
            }).ToListAsync();

        return new
        {
            generatedAt = DateTime.UtcNow,
            steps = new object[]
            {
                new { step = 1, title = "到货收货与上架", pending = putawayPending, doneToday = putawayDoneToday },
                new { step = 2, title = "生产领料与齐套发料", pending = wavesActive, doneToday = wavesHandedToday },
                new { step = 3, title = "线边仓触发式补料", pending = jitPending, doneToday = jitDoneToday },
                new { step = 4, title = "退料与余料闭环", pending = returnsOpen, doneToday = returnsClosedToday },
                new { step = 5, title = "ABC 循环盘点", pending = countsOpen + countsDiffPending + adjustPending, doneToday = countsClosedToday },
            },
            kitting,
            putaway = new { pending = putawayPending, doneToday = putawayDoneToday, rows = putawayRows },
            waves = new { active = wavesActive, handedToday = wavesHandedToday },
            lineSide = lineSideBoard,
            jit = new { pending = jitPending, doneToday = jitDoneToday },
            returns = new { open = returnsOpen, closedToday = returnsClosedToday, overConsumptionItems },
            remnants = new { inStockCount = remnantCount, inStockQty = remnantQty },
            counts = new { open = countsOpen, diffPending = countsDiffPending, closedToday = countsClosedToday, adjustPending },
            repeatDiffAlerts = repeatAlerts,
            exceptions,
            recentMovements = movements,
        };
    }
}