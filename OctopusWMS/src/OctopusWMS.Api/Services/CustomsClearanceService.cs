using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public record CreateClearanceRequest(
    long? CustomsDocumentId, long? HeadwayShipmentId, long? OutboundId,
    string DestinationCountry, string CustomsRegime, string? Remark);

public record ClearanceTransitionRequest(string Status, string? Note, string? Handler);

public record ResolveClearanceExceptionRequest(string Handler, string Resolution);

/// <summary>
/// CB-27 清关状态机：declared → inspection → released；
/// detained / returned / destroyed 为异常终态（detained 处理后可放行），异常自动生成异常单。
/// </summary>
public class CustomsClearanceService(WmsDbContext db, StockLedgerService ledger)
{
    private static readonly Dictionary<string, string[]> Transitions = new()
    {
        ["declared"] = ["inspection", "released", "detained", "returned", "destroyed"],
        ["inspection"] = ["released", "detained", "returned", "destroyed"],
        ["detained"] = ["released", "returned", "destroyed"],
        ["released"] = [],
        ["returned"] = [],
        ["destroyed"] = [],
    };

    public static readonly string[] ExceptionStatuses = ["detained", "returned", "destroyed"];

    public async Task<object> GetListAsync(string? status)
    {
        var q = db.Clearances.AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.ClearanceId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<object> GetExceptionsAsync(string? status)
    {
        var q = db.ClearanceExceptions.AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.ExceptionId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsCustomsClearance? Item, string? Error)> CreateAsync(CreateClearanceRequest req)
    {
        var country = (req.DestinationCountry ?? "").Trim().ToUpperInvariant();
        if (country.Length != 2) return (null, "目的国必须是 ISO 两位码");
        if (req.CustomsDocumentId is null && req.HeadwayShipmentId is null && req.OutboundId is null)
            return (null, "必须关联报关单、头程单或出库单");
        var item = new WmsCustomsClearance
        {
            ClearanceNo = $"CLR-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}",
            CustomsDocumentId = req.CustomsDocumentId, HeadwayShipmentId = req.HeadwayShipmentId,
            OutboundId = req.OutboundId, DestinationCountry = country,
            CustomsRegime = string.IsNullOrWhiteSpace(req.CustomsRegime) ? "9610" : req.CustomsRegime,
            Status = "declared", Remark = req.Remark, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Clearances.Add(item);
        await db.SaveChangesAsync();
        return (item, null);
    }

    public async Task<(WmsCustomsClearance? Item, string? Error)> TransitionAsync(long clearanceId, ClearanceTransitionRequest req)
    {
        var item = await db.Clearances.FindAsync(clearanceId);
        if (item is null) return (null, "清关单不存在");
        var next = (req.Status ?? "").Trim().ToLowerInvariant();
        if (!Transitions.TryGetValue(item.Status, out var allowed) || !allowed.Contains(next))
            return (null, $"非法清关状态流转：{item.Status} → {next}");

        // FIX-05：保税货清关放行时，把关联头程单对应的 bonded 库存转为 duty_paid。
        // 转换经 StockLedgerService.AdjustAsync 留流水账，与状态变更在同一个 SaveChanges 事务内。
        if (next == "released")
        {
            var (_, convertError) = await ConvertBondedToDutyPaidAsync(item);
            if (convertError is not null) return (null, convertError);
        }

        item.Status = next;
        item.UpdatedAt = DateTime.UtcNow;
        if (ExceptionStatuses.Contains(next))
            db.ClearanceExceptions.Add(new WmsClearanceException
            {
                ClearanceId = clearanceId, ExceptionType = next,
                Description = req.Note ?? $"清关状态进入 {next}",
                Severity = next == "detained" ? "critical" : "warning",
                Handler = req.Handler, CreatedAt = DateTime.UtcNow,
            });
        await db.SaveChangesAsync();
        return (item, null);
    }

    /// <summary>
    /// FIX-05：清关放行时把头程单目的地仓的保税库存转为完税库存。
    /// 仅处理关联头程单的清关单；无头程关联（如关联报关单/出库单）时不转换。
    /// 每条头程明细按自身数量在 bonded 库存内扣减，同量记入 duty_paid 库存，
    /// 两笔都经 AdjustAsync 写 BondedLedger。库存不足时只转现有量，绝不透支。
    /// </summary>
    private async Task<(int Converted, string? Error)> ConvertBondedToDutyPaidAsync(WmsCustomsClearance clearance)
    {
        if (!clearance.HeadwayShipmentId.HasValue) return (0, null);

        var shipment = await db.HeadwayShipments
            .Include(s => s.Items)
            .FirstOrDefaultAsync(s => s.ShipmentId == clearance.HeadwayShipmentId.Value);
        if (shipment is null || shipment.Items.Count == 0) return (0, null);

        var converted = 0m;
        foreach (var line in shipment.Items)
        {
            if (line.Quantity <= 0) continue;
            // 阶段 3.3：清关放行是「同仓同商品在两种监管态间切换」，正是复合分账键的核心场景。
            // 用精确复合键入口定位 (available,bonded) / (available,duty_paid)，显式声明监管维度，
            // 不依赖单值隐式映射；未回填存量行由入口内部回退到 StockType=bonded/duty_paid 命中。
            var bonded = await ledger.FindByDimensionsAsync(
                shipment.DestinationWarehouseId, line.PlmProductId, line.ProductName,
                StockStatuses.Available, CustomsStatuses.Bonded);
            if (bonded is null || bonded.Quantity <= 0) continue;

            var qty = Math.Min(line.Quantity, bonded.Quantity);
            var dutyPaid = await ledger.FindByDimensionsAsync(
                shipment.DestinationWarehouseId, line.PlmProductId, line.ProductName,
                StockStatuses.Available, CustomsStatuses.DutyPaid,
                productCode: bonded.ProductCode, createIfMissing: true);
            if (dutyPaid is null) return (0, $"无法定位完税库存：{line.ProductName}");

            var refNo = clearance.ClearanceNo;
            var transferredCost = bonded.AverageCost;
            var (_, outError) = await ledger.AdjustAsync(bonded, -qty, "CLEARANCE", refNo,
                "out", null, $"清关放行保税转出（{clearance.DestinationCountry}）");
            if (outError is not null) return (0, outError);
            var (_, inError) = await ledger.AdjustAsync(dutyPaid, qty, "CLEARANCE", refNo,
                "in", null, $"清关放行完税转入（{clearance.DestinationCountry}）",
                unitCost: transferredCost);
            if (inError is not null) return (0, inError);
            converted += qty;
        }
        return ((int)converted, null);
    }

    public async Task<(WmsClearanceException? Item, string? Error)> ResolveAsync(long exceptionId, ResolveClearanceExceptionRequest req)
    {
        var item = await db.ClearanceExceptions.FindAsync(exceptionId);
        if (item is null) return (null, "清关异常单不存在");
        if (item.Status == "closed") return (null, "异常单已关闭");
        if (string.IsNullOrWhiteSpace(req.Resolution)) return (null, "处理结论不能为空");
        item.Status = "closed";
        item.Handler = req.Handler;
        item.Resolution = req.Resolution;
        item.ClosedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (item, null);
    }
}
