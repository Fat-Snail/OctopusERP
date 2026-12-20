using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

/// <summary>WMS 跨系统回调的持久发件箱与投递器。</summary>
public class WmsOutboxService(WmsDbContext db, WebhookSender webhook, ILogger<WmsOutboxService> logger)
{
    public WmsOutboxMessage Add(string target, string path, object payload)
    {
        var message = new WmsOutboxMessage
        {
            Target = target,
            Path = path,
            PayloadJson = JsonSerializer.Serialize(payload),
            Status = "pending",
            Attempts = 0,
            NextAttemptAtUtc = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
        };
        db.OutboxMessages.Add(message);
        return message;
    }

    public async Task<bool> TryDeliverAsync(WmsOutboxMessage message, CancellationToken ct = default)
    {
        if (message.Status == "delivered") return true;
        message.Attempts++;
        var (ok, error) = await webhook.DeliverAsync(message.Target, message.Path, message.PayloadJson, ct);
        if (ok)
        {
            message.Status = "delivered";
            message.DeliveredAt = DateTime.UtcNow;
            message.LastError = null;
        }
        else
        {
            message.LastError = error;
            if (message.Attempts >= 10)
            {
                message.Status = "dead";
                logger.LogError("Outbox event {Id} to {Target} moved to dead after {Attempts} attempts: {Error}",
                    message.Id, message.Target, message.Attempts, error);
            }
            else
            {
                var seconds = Math.Min(300, 5 * (int)Math.Pow(2, Math.Min(message.Attempts - 1, 6)));
                message.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(seconds);
            }
        }
        await db.SaveChangesAsync(ct);
        return ok;
    }

    public async Task<int> DispatchDueAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var rows = await db.OutboxMessages
            .Where(x => x.Status == "pending" && x.NextAttemptAtUtc <= now)
            .OrderBy(x => x.Id).Take(50).ToListAsync(ct);
        var delivered = 0;
        foreach (var row in rows)
            if (await TryDeliverAsync(row, ct)) delivered++;
        return delivered;
    }

    public async Task<List<WmsOutboxMessage>> ListAsync(string? status, int limit = 100, CancellationToken ct = default)
    {
        var q = db.OutboxMessages.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        return await q.OrderByDescending(x => x.Id).Take(Math.Clamp(limit, 1, 500)).ToListAsync(ct);
    }

    /// <summary>人工立即重发：重置失败计数，再尝试一次投递。已送达不可重发。</summary>
    public async Task<(WmsOutboxMessage? Message, string? Error)> RetryAsync(long id, CancellationToken ct = default)
    {
        var message = await db.OutboxMessages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (message is null) return (null, "发件箱消息不存在");
        if (message.Status == "delivered") return (message, "消息已送达，无需重试");
        message.Status = "pending";
        message.Attempts = 0;
        message.LastError = null;
        message.NextAttemptAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        var ok = await TryDeliverAsync(message, ct);
        return (message, ok ? null : message.LastError ?? "投递失败");
    }
}

public class WmsOutboxWorker(
    IServiceScopeFactory scopes, IConfiguration config, ILogger<WmsOutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Outbox:WorkerEnabled", true)) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var outbox = scope.ServiceProvider.GetRequiredService<WmsOutboxService>();
                await outbox.DispatchDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "WMS outbox dispatch iteration failed");
            }
        }
    }
}
