using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OctopusUMC.Core.Domain.Entities;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace OctopusUMC.Infrastructure.Persistence;

/// <summary>一次请求内由 EF SaveChanges 捕获的实体变更快照。</summary>
public sealed record EntityChange(string Entity, string Action, string? Before, string? After);

/// <summary>请求级变更收集器；由 Action Filter 在写审计事件时 Drain。</summary>
public sealed class AuditChangeCollector
{
    private readonly List<EntityChange> _changes = new();

    public void Add(EntityChange change) => _changes.Add(change);

    /// <summary>取出并清空，避免同一请求多次 SaveChanges 造成重复快照。</summary>
    public List<EntityChange> Drain()
    {
        var snapshot = _changes.ToList();
        _changes.Clear();
        return snapshot;
    }
}

/// <summary>
/// 在 EF SaveChanges 之前收集 Added / Modified / Deleted 的前后值。
/// 日志类实体自身不收集，避免审计写库触发递归采集。
/// </summary>
public sealed class AuditSaveChangesInterceptor(AuditChangeCollector collector) : SaveChangesInterceptor
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData, InterceptionResult<int> result)
    {
        Collect(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Collect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Collect(DbContext? context)
    {
        if (context is not ApplicationDbContext) return;

        foreach (var entry in context.ChangeTracker.Entries())
        {
            var action = entry.State switch
            {
                EntityState.Added => "create",
                EntityState.Modified => "update",
                EntityState.Deleted => "delete",
                _ => null
            };
            if (action is null || IsLogEntity(entry.Entity)) continue;

            var entity = entry.Metadata.GetTableName() ?? entry.Entity.GetType().Name;
            var before = action == "create" ? null : Serialize(entry.OriginalValues);
            var after = action == "delete" ? null : Serialize(entry.CurrentValues);
            collector.Add(new EntityChange(entity, action, before, after));
        }
    }

    private static bool IsLogEntity(object entity) => entity is AuditLog or OperLog or LoginInfo or JobLog;

    private static string Serialize(PropertyValues values)
    {
        var dict = new Dictionary<string, object?>();
        foreach (var property in values.Properties)
        {
            var raw = values[property.Name];
            object? value = raw switch
            {
                null => null,
                string s => s,
                DateTime dt => dt.ToString("O"),
                DateTimeOffset dto => dto.ToString("O"),
                bool b => b,
                byte[] => "<binary>",
                _ => raw.ToString()
            };
            dict[property.Name] = AuditSensitivity.MaskValue(property.Name, value);
        }
        return JsonSerializer.Serialize(dict, JsonOptions);
    }
}
