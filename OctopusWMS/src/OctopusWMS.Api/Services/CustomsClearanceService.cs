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
public class CustomsClearanceService(WmsDbContext db)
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
