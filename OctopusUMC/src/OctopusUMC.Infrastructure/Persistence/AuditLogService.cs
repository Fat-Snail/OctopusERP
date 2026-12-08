using Microsoft.EntityFrameworkCore;
using OctopusUMC.Core.Domain.Entities;

namespace OctopusUMC.Infrastructure.Persistence;

/// <summary>审计查询条件（与网关 AuditQuery 字段对齐，另加租户与关键字）。</summary>
public sealed record AuditQuery(
    string? System = null,
    string? Tenant = null,
    string? UserId = null,
    string? Operation = null,
    int? Status = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    string? Keyword = null,
    int PageNum = 1,
    int PageSize = 50);

/// <summary>
/// 审计事件读写口：只暴露 Append / Query / Find，刻意不提供 Update / Delete。
/// 持久化层还在 ApplicationDbContext 里二次拦截 Modified / Deleted 状态。
/// </summary>
public sealed class AuditLogService(ApplicationDbContext db)
{
    public void Append(AuditLog entry)
    {
        db.AuditLogs.Add(entry);
        db.SaveChanges();
    }

    public AuditLog? Find(long eventId) =>
        db.AuditLogs.AsNoTracking().FirstOrDefault(e => e.EventId == eventId);

    public (List<AuditLog> Rows, int Total) Query(AuditQuery q)
    {
        var query = Filter(db.AuditLogs.AsNoTracking(), q);
        var total = query.Count();
        var rows = query
            .OrderByDescending(e => e.EventId)
            .Skip((Math.Max(1, q.PageNum) - 1) * ClampPageSize(q.PageSize))
            .Take(ClampPageSize(q.PageSize))
            .ToList();
        return (rows, total);
    }

    /// <summary>导出用：不分页，硬上限 5000 条，避免拖垮服务。</summary>
    public List<AuditLog> Export(AuditQuery q) =>
        Filter(db.AuditLogs.AsNoTracking(), q)
            .OrderByDescending(e => e.EventId)
            .Take(5000)
            .ToList();

    private static IQueryable<AuditLog> Filter(IQueryable<AuditLog> query, AuditQuery q)
    {
        if (!string.IsNullOrWhiteSpace(q.System)) query = query.Where(e => e.System == q.System);
        if (!string.IsNullOrWhiteSpace(q.Tenant)) query = query.Where(e => e.Tenant == q.Tenant);
        if (!string.IsNullOrWhiteSpace(q.UserId)) query = query.Where(e => e.UserId == q.UserId);
        if (!string.IsNullOrWhiteSpace(q.Operation)) query = query.Where(e => e.Operation.Contains(q.Operation));
        if (q.Status.HasValue) query = query.Where(e => e.Status == q.Status.Value);
        if (q.From.HasValue) query = query.Where(e => e.OccurredAt >= q.From.Value);
        if (q.To.HasValue) query = query.Where(e => e.OccurredAt <= q.To.Value);
        if (!string.IsNullOrWhiteSpace(q.Keyword))
            query = query.Where(e => e.Path.Contains(q.Keyword)
                                  || e.UserId.Contains(q.Keyword)
                                  || e.Operation.Contains(q.Keyword));
        return query;
    }

    private static int ClampPageSize(int size) => Math.Clamp(size, 1, 200);
}
