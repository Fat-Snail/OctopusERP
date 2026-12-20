using Microsoft.EntityFrameworkCore;
using OctopusCRM.Api.Persistence;
using System.Text.Json;

namespace OctopusCRM.Api.Services;

public class CrmOutboxService(CrmDbContext db, WebhookSender webhook)
{
    public CrmOutboxMessage Add(string target, string path, object payload)
    {
        var message = new CrmOutboxMessage
        {
            Target = target, Path = path, PayloadJson = JsonSerializer.Serialize(payload),
            Status = "pending", NextAttemptAtUtc = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
        };
        db.OutboxMessages.Add(message);
        return message;
    }

    public async Task<bool> TryDeliverAsync(CrmOutboxMessage message, CancellationToken ct = default)
    {
        if (message.Status == "delivered") return true;
        message.Attempts++;
        var (ok, error) = await webhook.DeliverAsync(message.Target, message.Path, message.PayloadJson, ct);
        if (ok)
        {
            message.Status = "delivered";
            message.DeliveredAt = DateTime.UtcNow;
            message.LastError = null;
            await ApplyDeliveryOutcomeAsync(message, ct);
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

    /// <summary>FIN 回款核销回调成功后才推进本地回款 confirmed；回款确认由 FIN 幂等保证。</summary>
    private async Task ApplyDeliveryOutcomeAsync(CrmOutboxMessage message, CancellationToken ct)
    {
        if (message.Path != "/api/webhook/crm/payment-received") return;
        try
        {
            using var doc = JsonDocument.Parse(message.PayloadJson);
            if (!doc.RootElement.TryGetProperty("crmPaymentId", out var idProp)
                || !idProp.TryGetInt64(out var paymentId)) return;
            var payment = await db.Payments.FirstOrDefaultAsync(x => x.PaymentId == paymentId, ct);
            if (payment is null || payment.Status is not ("approved" or "pending")) return;
            if (payment.Status == "pending" && payment.Amount >= PaymentService.ApprovalThreshold) return;
            payment.Status = "confirmed";
        }
        catch (JsonException) { /* 非预期载荷不影响发件箱成功状态，留给人工排查 */ }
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

    public async Task<List<CrmOutboxMessage>> ListAsync(string? status, int limit = 100, CancellationToken ct = default)
    {
        var q = db.OutboxMessages.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        return await q.OrderByDescending(x => x.Id).Take(Math.Clamp(limit, 1, 500)).ToListAsync(ct);
    }

    public async Task<(CrmOutboxMessage? Message, string? Error)> RetryAsync(long id, CancellationToken ct = default)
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

public class CrmOutboxWorker(
    IServiceScopeFactory scopes, IConfiguration config, ILogger<CrmOutboxWorker> logger) : BackgroundService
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
                await scope.ServiceProvider.GetRequiredService<CrmOutboxService>().DispatchDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "CRM outbox dispatch iteration failed"); }
        }
    }
}
