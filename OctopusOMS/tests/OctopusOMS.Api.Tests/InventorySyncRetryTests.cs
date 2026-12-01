using FluentAssertions;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore;
using OctopusOMS.Api.Channels;
using OctopusOMS.Api.Persistence;
using OctopusOMS.Api.Services;

namespace OctopusOMS.Api.Tests;

/// <summary>FR-06 渠道库存回写事件落库、失败重试退避、告警与手动重试。</summary>
public class InventorySyncRetryTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private readonly OmsTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public InventorySyncRetryTests(OmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task SuccessfulPush_RecordsSuccessEvent()
    {
        var sku = $"EVOK-{Guid.NewGuid():N}";
        var wh = $"WH-EV-{Guid.NewGuid().ToString("N")[..5]}";
        await PostJson("/api/inventory/wms/apply", new
        {
            channelSkuCode = sku, warehouseCode = wh, availableQty = 7, plmProductId = (long?)null
        });

        var pushed = await PostJson("/api/inventory/push/6", new { skuCodes = new[] { sku } });
        Code(pushed).Should().Be(200);

        var events = await GetJson($"/api/inventory/sync-events?shopId=6&status=success");
        Field(events, "data").EnumerateArray().Should()
            .Contain(x => x.GetProperty("channelSkuCode").GetString() == sku);
    }

    [Fact]
    public async Task FailedPush_QueuesPendingEvent_AndCoordinatorRetriesWithBackoff()
    {
        // 直接构造带失败客户端的服务与协调器，验证失败落库 + 退避 + 告警
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var timeProvider = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var alerts = new RecordingAlertSink();
        var failing = new FailingPushClient();
        var service = new InventorySyncService(db,
            scope.ServiceProvider.GetRequiredService<InventoryRuleService>(),
            failing, NullLogger<InventorySyncService>.Instance);
        var coordinator = new InventorySyncRetryCoordinator(db, service, timeProvider, alerts);

        var ev = new OmsInventorySyncEvent
        {
            ShopId = 6, ChannelSkuCode = $"FAIL-{Guid.NewGuid():N}", Quantity = 3,
            Status = "pending", NextRetryAt = timeProvider.GetUtcNow().UtcDateTime,
            CreatedAt = timeProvider.GetUtcNow().UtcDateTime, UpdatedAt = timeProvider.GetUtcNow().UtcDateTime,
        };
        db.InventorySyncEvents.Add(ev);
        await db.SaveChangesAsync();

        (await coordinator.RunOnceAsync(default)).Should().BeTrue();
        var after = await db.InventorySyncEvents.AsNoTracking().SingleAsync(x => x.EventId == ev.EventId);
        after.Status.Should().Be("retry_waiting");
        after.RetryCount.Should().Be(1);
        after.ErrorMessage.Should().Contain("boom");
        after.NextRetryAt.Should().Be(timeProvider.GetUtcNow().UtcDateTime.AddMinutes(1));
        alerts.Notifications.Should().HaveCount(0); // 第 1 次失败未达告警阈值

        // 达到第 3 次失败触发告警（时间需推进到 NextRetryAt 之后才能领取）
        timeProvider.Advance(TimeSpan.FromMinutes(2));
        await coordinator.RunOnceAsync(default);
        after = await db.InventorySyncEvents.AsNoTracking().SingleAsync(x => x.EventId == ev.EventId);
        after.RetryCount.Should().Be(2);
        timeProvider.Advance(TimeSpan.FromMinutes(6));
        await coordinator.RunOnceAsync(default);
        after = await db.InventorySyncEvents.AsNoTracking().SingleAsync(x => x.EventId == ev.EventId);
        after.RetryCount.Should().Be(3);
        alerts.Notifications.Should().HaveCount(1);
    }

    [Fact]
    public async Task ManualRetry_SucceedsWhenPushRecovers()
    {
        var sku = $"RETRY-{Guid.NewGuid():N}";
        var wh = $"WH-R-{Guid.NewGuid().ToString("N")[..5]}";
        await PostJson("/api/inventory/wms/apply", new
        {
            channelSkuCode = sku, warehouseCode = wh, availableQty = 5, plmProductId = (long?)null
        });
        await PostJson("/api/inventory/push/6", new { skuCodes = new[] { sku } });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        // 人为把事件改为失败态，再走手动重试（此时 adapter 正常）
        var ev = await db.InventorySyncEvents.OrderByDescending(x => x.EventId).FirstAsync(x => x.ChannelSkuCode == sku);
        ev.Status = "manual_action";
        ev.ErrorMessage = "previous failure";
        await db.SaveChangesAsync();

        var retried = await PostJson($"/api/inventory/sync-events/{ev.EventId}/retry", new { });
        Code(retried).Should().Be(200);

        var after = await db.InventorySyncEvents.AsNoTracking().SingleAsync(x => x.EventId == ev.EventId);
        after.Status.Should().Be("success");
        after.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public void RetryPolicy_BackoffSequence_EndsAtManualAction()
    {
        InventorySyncRetryPolicy.GetDelay(1).Should().Be(TimeSpan.FromMinutes(1));
        InventorySyncRetryPolicy.GetDelay(3).Should().Be(TimeSpan.FromMinutes(15));
        InventorySyncRetryPolicy.GetDelay(5).Should().Be(TimeSpan.FromMinutes(60));
        InventorySyncRetryPolicy.GetDelay(6).Should().BeNull();
    }

    // ── helpers ───────────────────────────────────────────────────────

    private async Task<JsonDocument> PostJson(string url, object body)
    {
        var resp = await _client.PostAsJsonAsync(url, body, Json);
        return (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
    }

    private async Task<JsonDocument> GetJson(string url)
    {
        var resp = await _client.GetAsync(url);
        return (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
    }

    private static JsonElement Field(JsonDocument doc, string name) => doc.RootElement.GetProperty(name);
    private static int Code(JsonDocument doc) => doc.RootElement.GetProperty("code").GetInt32();

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    private sealed class FailingPushClient : IInventoryPushClient
    {
        public Task<(bool, string)> PushStockAsync(long shopId, IReadOnlyList<ChannelStockSyncItem> items, CancellationToken ct = default)
            => Task.FromResult<(bool, string)>((false, "boom"));
    }

    private sealed class RecordingAlertSink : IInventorySyncAlertSink
    {
        public List<OmsInventorySyncEvent> Notifications { get; } = new();
        public void Notify(OmsInventorySyncEvent ev, int failedAttempts) => Notifications.Add(ev);
    }
}
