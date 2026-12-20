using Microsoft.EntityFrameworkCore;
using OctopusOA.Api.Persistence;
using System.Text.Json;

namespace OctopusOA.Api.Services;

public class OaOutboxService(OaDbContext db, WebhookSender webhook)
{
    public OaOutboxMessage Add(string target, string path, object payload)
    {
        var message = new OaOutboxMessage
        {
            Target = target, Path = path, PayloadJson = JsonSerializer.Serialize(payload),
            Status = "pending", NextAttemptAtUtc = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
        };
        db.OutboxMessages.Add(message);
        return message;
    }

    public async Task<OaOutboxMessage> EnqueueAsync(string target, string path, object payload, CancellationToken ct = default)
    {
        var message = Add(target, path, payload);
        await db.SaveChangesAsync(ct);
        return message;
    }

    public async Task<bool> TryDeliverAsync(OaOutboxMessage message, CancellationToken ct = default)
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
            if (message.Attempts >= 10) message.Status = "dead";
            else message.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(
                Math.Min(300, 5 * (int)Math.Pow(2, Math.Min(message.Attempts - 1, 6))));
        }
        await db.SaveChangesAsync(ct);
        return ok;
    }

    public async Task<int> DispatchDueAsync(CancellationToken ct = default)
    {
        var rows = await db.OutboxMessages
            .Where(x => x.Status == "pending" && x.NextAttemptAtUtc <= DateTime.UtcNow)
            .OrderBy(x => x.Id).Take(50).ToListAsync(ct);
        var count = 0;
        foreach (var row in rows)
            if (await TryDeliverAsync(row, ct)) count++;
        return count;
    }

    public async Task<List<OaOutboxMessage>> ListAsync(string? status, int limit = 100, CancellationToken ct = default)
    {
        var q = db.OutboxMessages.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        return await q.OrderByDescending(x => x.Id).Take(Math.Clamp(limit, 1, 500)).ToListAsync(ct);
    }

    public async Task<(OaOutboxMessage? Message, string? Error)> RetryAsync(long id, CancellationToken ct = default)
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

public class OaOutboxWorker(
    IServiceScopeFactory scopes, IConfiguration config, ILogger<OaOutboxWorker> logger) : BackgroundService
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
                await scope.ServiceProvider.GetRequiredService<OaOutboxService>().DispatchDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "OA outbox dispatch iteration failed"); }
        }
    }
}
