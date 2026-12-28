using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusOMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>P3：订单模拟锁库演示种子与幂等性。</summary>
public class OrderLockDemoSeedTests : IClassFixture<OmsTestFactory>
{
    private readonly OmsTestFactory _factory;
    private readonly HttpClient _client;

    public OrderLockDemoSeedTests(OmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task DemoLocks_AreSeeded_WithAllStates_AndSummaryIsPopulated()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var locks = await db.OrderLocks.ToListAsync();
        locks.Should().Contain(l => l.Status == "held" && l.ExpiresAt > DateTime.UtcNow.AddMinutes(20));
        locks.Should().Contain(l => l.Status == "held" && l.ExpiresAt > DateTime.UtcNow.AddMinutes(4)
            && l.ExpiresAt < DateTime.UtcNow.AddMinutes(6));
        locks.Should().Contain(l => l.Status == "held" && l.ExpiresAt == null);
        locks.Should().Contain(l => l.Status == "consumed" && l.ReleaseReason == "wms_consumed");
        locks.Should().Contain(l => l.Status == "released" && l.ReleaseReason == "payment_timeout");
        locks.Should().Contain(l => l.Status == "transferred");
        locks.Should().Contain(l => l.SourceOperationId == "DEMO-LINEAGE-MERGE-1");
        (await db.OrderLockEvents.CountAsync()).Should().BeGreaterThan(0);

        var resp = await _client.GetAsync("/api/order-locks/summary");
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("heldCount").GetInt32().Should().BeGreaterThan(0);
        data.GetProperty("heldQty").GetInt32().Should().BeGreaterThan(0);
        data.GetProperty("expiringSoonCount").GetInt32().Should().BeGreaterThan(0);
        data.GetProperty("cancelledHeldQty").GetInt32().Should().BeGreaterThan(0);
        data.GetProperty("consumedQty").GetInt32().Should().BeGreaterThan(0);
        data.GetProperty("releasedQty").GetInt32().Should().BeGreaterThan(0);
    }

    [Fact]
    public void Seed_IsIdempotent()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var before = db.OrderLocks.Count();
        OmsDbSeeder.SeedOrderLockDemo(db);
        db.OrderLocks.Count().Should().Be(before);
    }

    /// <summary>回归：进程重启后新 DbContext 未预加载订单明细，种子必须能自行 Include 而不崩溃。</summary>
    [Fact]
    public void Seed_OnFreshContextWithExistingOrders_DoesNotThrow()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var before = db.OrderLocks.Count();
        db.ChangeTracker.Clear();
        OmsDbSeeder.SeedOrderLockDemo(db);
        db.OrderLocks.Count().Should().Be(before);
    }
}
