using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>FR-06 渠道库存回写失败退避策略：1/5/15/30/60 分钟，超过 5 次转人工。</summary>
public static class InventorySyncRetryPolicy
{
    private static readonly int[] Minutes = [1, 5, 15, 30, 60];

    public static TimeSpan? GetDelay(int failedAttempt) =>
        failedAttempt is >= 1 and <= 5 ? TimeSpan.FromMinutes(Minutes[failedAttempt - 1]) : null;
}

/// <summary>FR-06 差异告警出口。默认记 Warning 日志；配置 Inventory:AlertWebhook 后额外 POST 通知。</summary>
public interface IInventorySyncAlertSink
{
    void Notify(OmsInventorySyncEvent ev, int failedAttempts);
}

public sealed class InventorySyncAlertSink(
    IConfiguration config,
    IHttpClientFactory httpFactory,
    ILogger<InventorySyncAlertSink> logger) : IInventorySyncAlertSink
{
    public void Notify(OmsInventorySyncEvent ev, int failedAttempts)
    {
        logger.LogWarning(
            "[inventory-sync-alert] shop={ShopId} sku={Sku} attempts={Attempts} status={Status} error={Error}",
            ev.ShopId, ev.ChannelSkuCode, failedAttempts, ev.Status, ev.ErrorMessage);

        var webhook = config["Inventory:AlertWebhook"];
        if (string.IsNullOrWhiteSpace(webhook)) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var payload = JsonSerializer.Serialize(new
                {
                    type = "inventory_sync_alert",
                    ev.EventId, ev.ShopId, ev.ChannelSkuCode, ev.Quantity,
                    ev.Status, ev.RetryCount, ev.ErrorMessage, ev.UpdatedAt,
                });
                using var client = httpFactory.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(5);
                using var req = new HttpRequestMessage(HttpMethod.Post, webhook)
                { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
                await client.SendAsync(req);
            }
            catch (Exception ex) { logger.LogWarning(ex, "[inventory-sync-alert] webhook 通知失败"); }
        });
    }
}

/// <summary>
/// FR-06 重试试协调器：从 oms_inventory_sync_event 队列领取一条失败事件，
/// 用租约防止并发重复处理，成功后置 success，失败按退避策略重排；超过上限转 manual_action 并告警。
/// </summary>
public sealed class InventorySyncRetryCoordinator(
    OmsDbContext db,
    InventorySyncService sync,
    TimeProvider timeProvider,
    IInventorySyncAlertSink? alerts = null)
{
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var candidate = await db.InventorySyncEvents.AsNoTracking()
            .Where(x => (x.Status == "pending" || x.Status == "retry_waiting") &&
                        (!x.NextRetryAt.HasValue || x.NextRetryAt <= now) &&
                        (!x.LeaseUntil.HasValue || x.LeaseUntil <= now))
            .OrderBy(x => x.NextRetryAt).ThenBy(x => x.CreatedAt)
            .Select(x => (long?)x.EventId).FirstOrDefaultAsync(ct);
        if (!candidate.HasValue) return false;

        var claimed = await db.InventorySyncEvents
            .Where(x => x.EventId == candidate.Value && (!x.LeaseUntil.HasValue || x.LeaseUntil <= now))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "syncing")
                .SetProperty(x => x.LeaseUntil, now.AddMinutes(2))
                .SetProperty(x => x.UpdatedAt, now), ct);
        if (claimed == 0) return false;

        await AttemptAsync(candidate.Value, now, ct);
        return true;
    }

    /// <summary>运营手动立即重试：重置租约后执行一次，返回是否成功。</summary>
    public async Task<(bool ok, string message)> RetryNowAsync(long eventId, CancellationToken ct = default)
    {
        var ev = await db.InventorySyncEvents.FirstOrDefaultAsync(x => x.EventId == eventId, ct);
        if (ev == null) return (false, "事件不存在");
        if (ev.Status == "success") return (false, "该事件已成功，无需重试");

        var now = DateTime.UtcNow;
        ev.Status = "syncing";
        ev.LeaseUntil = now.AddMinutes(2);
        ev.NextRetryAt = now;
        ev.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return await AttemptAsync(eventId, now, ct);
    }

    private async Task<(bool ok, string message)> AttemptAsync(long eventId, DateTime now, CancellationToken ct)
    {
        var ok = true;
        var message = "ok";
        try
        {
            await sync.RetryEventAsync(eventId, ct);
        }
        catch (Exception ex)
        {
            ok = false;
            message = ex.Message;
            db.ChangeTracker.Clear();
            var ev = await db.InventorySyncEvents.SingleAsync(x => x.EventId == eventId, ct);
            if (ev.Status == "syncing")
            {
                ev.RetryCount++;
                var delay = InventorySyncRetryPolicy.GetDelay(ev.RetryCount);
                ev.Status = delay.HasValue ? "retry_waiting" : "manual_action";
                ev.NextRetryAt = delay.HasValue ? now.Add(delay.Value) : null;
            }
            else if (ev.Status == "manual_action")
            {
                ev.NextRetryAt = null;
            }
            ev.LeaseUntil = null;
            ev.ErrorMessage = ex.Message;
            ev.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            // 与 MES 同步一致：连续 3 次失败或转人工时才告警，避免告警轰炸
            if (ev.Status == "manual_action" || ev.RetryCount == 3)
                alerts?.Notify(ev, ev.RetryCount);
        }
        return (ok, message);
    }
}

/// <summary>FR-06 后台重试 worker：默认启用，轮询间隔 Inventory:SyncPollSeconds（2~300 秒）。</summary>
public sealed class InventorySyncRetryWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration config,
    ILogger<InventorySyncRetryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Inventory:SyncWorkerEnabled", true)) return;
        var seconds = Math.Clamp(config.GetValue("Inventory:SyncPollSeconds", 10), 2, 300);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var processed = await scope.ServiceProvider
                    .GetRequiredService<InventorySyncRetryCoordinator>()
                    .RunOnceAsync(stoppingToken);
                if (!processed)
                    await Task.Delay(TimeSpan.FromSeconds(seconds), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                logger.LogError(ex, "OMS 库存回写重试后台任务执行失败");
                await Task.Delay(TimeSpan.FromSeconds(seconds), stoppingToken);
            }
        }
    }
}
