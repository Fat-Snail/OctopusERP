using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OctopusWMS.Api.Services;

/// <summary>
/// CB-39 统一审计与域事件：对齐 Gateway AuditEvent 模型，只提供 Append/Query（追加写不可篡改）。
/// 参数脱敏后在 OperationLogFilter 中落库；域事件用于跨境异常统一入口，可关闭/推送告警。
/// </summary>
public class WmsAuditService(WmsDbContext db)
{
    private static readonly Regex SensitiveKey = new(
        "\"(password|token|secret|authorization|apikey|api_key)\"\\s*:\\s*\"[^\"]*\"",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public async Task AppendAsync(string operation, string method, string path, string? paramJson,
        string userId, int status, long costMs, string? error, DateTimeOffset occurredAt)
    {
        db.AuditEvents.Add(new WmsAuditEvent
        {
            Operation = operation, Method = method, Path = path,
            Params = Mask(paramJson), UserId = userId, Status = status,
            CostMs = costMs, Error = error, OccurredAt = occurredAt,
            TraceId = Activity.Current?.TraceId.ToString() ?? string.Empty,
        });
        await db.SaveChangesAsync();
    }

    public async Task<object> QueryAsync(string? userId, string? operation, int? status, DateTime? from, DateTime? to, int take = 200)
    {
        var q = db.AuditEvents.AsQueryable();
        if (!string.IsNullOrWhiteSpace(userId)) q = q.Where(x => x.UserId == userId);
        if (!string.IsNullOrWhiteSpace(operation)) q = q.Where(x => x.Operation.Contains(operation));
        if (status.HasValue) q = q.Where(x => x.Status == status);
        if (from.HasValue) q = q.Where(x => x.OccurredAt >= from.Value);
        if (to.HasValue) q = q.Where(x => x.OccurredAt <= to.Value);
        var rows = await q.OrderByDescending(x => x.EventId).Take(Math.Clamp(take, 1, 1000)).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<WmsDomainEvent> RaiseAsync(string eventType, string refType, string refNo,
        string severity = "warning", object? payload = null, long? ownerId = null)
    {
        var ev = new WmsDomainEvent
        {
            EventType = eventType, Severity = severity, RefType = refType, RefNo = refNo,
            OwnerId = ownerId, PayloadJson = payload is null ? null : JsonSerializer.Serialize(payload),
            Status = "open", TraceId = Activity.Current?.TraceId.ToString() ?? string.Empty,
            CreatedAt = DateTime.UtcNow,
        };
        db.DomainEvents.Add(ev);
        await db.SaveChangesAsync();
        return ev;
    }

    public async Task<object> QueryEventsAsync(string? eventType, string? status, int take = 200)
    {
        var q = db.DomainEvents.AsQueryable();
        if (!string.IsNullOrWhiteSpace(eventType)) q = q.Where(x => x.EventType == eventType);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.EventId).Take(Math.Clamp(take, 1, 1000)).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<bool> CloseEventAsync(long id, string? note)
    {
        var ev = await db.DomainEvents.FindAsync(id);
        if (ev is null || ev.Status == "closed") return false;
        ev.Status = "closed";
        ev.ClosedAt = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(note))
            ev.PayloadJson = string.IsNullOrWhiteSpace(ev.PayloadJson)
                ? JsonSerializer.Serialize(new { closeNote = note })
                : ev.PayloadJson;
        await db.SaveChangesAsync();
        return true;
    }

    private static string Mask(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "{}";
        if (json.Length > 4000) json = json[..4000] + "...";
        return SensitiveKey.Replace(json, m =>
        {
            var colon = m.Value.IndexOf(':');
            return m.Value[..(colon + 1)] + "\"***\"";
        });
    }
}
