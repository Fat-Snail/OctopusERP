using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusOMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>P2：查询/报表、倒计时、取消释放、支付清倒计时、WMS 兑现、超时与对账、权限与数据范围。</summary>
public class OrderLockApiTests : IClassFixture<OmsTestFactory>
{
    private readonly OmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public OrderLockApiTests(OmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private static HttpRequestMessage Req(HttpMethod m, string url, string role = "admin", string userId = "1", object? body = null)
    {
        var req = new HttpRequestMessage(m, url);
        req.Headers.Add("X-Test-UserId", userId);
        req.Headers.Add("X-Test-Role", role);
        if (body is not null) req.Content = JsonContent.Create(body, options: Json);
        return req;
    }

    private static JsonDocument Doc(HttpResponseMessage r) =>
        JsonDocument.Parse(r.Content.ReadAsStringAsync().GetAwaiter().GetResult());

    private async Task<(long orderId, string sku, string wh)> CreateLockedOrder(string tag, long createdBy = 1)
    {
        var sku = $"LAPI-{tag}-{Guid.NewGuid():N}"[..28];
        var wh = $"WH-LAPI-{Guid.NewGuid().ToString("N")[..5]}";
        await UpsertStock(sku, wh, 10);
        var ruleId = await CreateAllocateRule(sku, [wh], "block", 250);
        try
        {
            var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/order", body: new
            {
                shopId = 1L, externalOrderNo = $"LAPI-{Guid.NewGuid():N}", customerName = "锁库接口测试",
                items = new[] { new { channelSkuCode = sku, productName = "test", spec = "", quantity = 3m, unitPrice = 10m } }
            }));
            using var doc = Doc(resp);
            doc.RootElement.GetProperty("code").GetInt32().Should().Be(200, doc.RootElement.GetProperty("msg").GetString());
            return (doc.RootElement.GetProperty("data").GetProperty("orderId").GetInt64(), sku, wh);
        }
        finally { await _client.DeleteAsync($"/api/inventory/rules/{ruleId}"); }
    }

    [Fact]
    public async Task Cancel_ReleasesLocksAndRestoresSellable()
    {
        var (orderId, sku, wh) = await CreateLockedOrder("CAN");
        var resp = await _client.SendAsync(Req(HttpMethod.Put, $"/api/order/{orderId}/cancel", body: new { reason = "测试作废" }));
        Doc(resp).RootElement.GetProperty("code").GetInt32().Should().Be(200);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var locks = await db.OrderLocks.Where(l => l.OrderId == orderId).ToListAsync();
        locks.Should().OnlyContain(l => l.Status == "released" && l.ReleaseReason == "order_cancelled");
        var stock = await db.InventoryStocks.FirstAsync(s => s.ChannelSkuCode == sku && s.WarehouseCode == wh);
        stock.LockedQty.Should().Be(0);
        stock.AvailableQty.Should().Be(10);
    }

    [Fact]
    public async Task Pay_ClearsCountdown_AndPushWms_Consumes()
    {
        var (orderId, sku, wh) = await CreateLockedOrder("PAY");
        var pay = await _client.SendAsync(Req(HttpMethod.Put, $"/api/order/{orderId}/pay", body: new { amount = 30m }));
        Doc(pay).RootElement.GetProperty("code").GetInt32().Should().Be(200);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
            var held = await db.OrderLocks.Where(l => l.OrderId == orderId && l.Status == "held").ToListAsync();
            held.Should().NotBeEmpty();
            held.Should().OnlyContain(l => l.ExpiresAt == null);
            (await db.OrderLockEvents.CountAsync(e => e.OrderId == orderId && e.Action == "renew")).Should().BeGreaterThan(0);
        }

        var push = await _client.SendAsync(Req(HttpMethod.Put, $"/api/order/{orderId}/push-wms"));
        Doc(push).RootElement.GetProperty("code").GetInt32().Should().Be(200);

        using var scope2 = _factory.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<OmsDbContext>();
        (await db2.OrderLocks.CountAsync(l => l.OrderId == orderId && l.Status == "consumed")).Should().BeGreaterThan(0);
        var stock = await db2.InventoryStocks.FirstAsync(s => s.ChannelSkuCode == sku && s.WarehouseCode == wh);
        stock.AvailableQty.Should().Be(7);
        stock.LockedQty.Should().Be(0);
    }

    [Fact]
    public async Task ExpireNow_AutoCancelsUnpaidOrderAndReleases()
    {
        var (orderId, sku, wh) = await CreateLockedOrder("EXP");
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
            foreach (var l in await db.OrderLocks.Where(l => l.OrderId == orderId).ToListAsync())
                l.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/order-locks/expire-now"));
        Doc(resp).RootElement.GetProperty("data").GetInt32().Should().BeGreaterThan(0);

        using var scope2 = _factory.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<OmsDbContext>();
        (await db2.Orders.FindAsync(orderId))!.Status.Should().Be("cancelled");
        (await db2.OrderLocks.CountAsync(l => l.OrderId == orderId && l.Status == "released")).Should().BeGreaterThan(0);
        (await db2.OrderLockEvents.CountAsync(e => e.OrderId == orderId && e.Action == "expire")).Should().BeGreaterThan(0);
        var stock = await db2.InventoryStocks.FirstAsync(s => s.ChannelSkuCode == sku && s.WarehouseCode == wh);
        stock.LockedQty.Should().Be(0);
    }

    [Fact]
    public async Task Reconcile_RepairsCancelledOrderHeldLocks()
    {
        var (orderId, sku, wh) = await CreateLockedOrder("REC");
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
            (await db.Orders.FindAsync(orderId))!.Status = "cancelled";
            await db.SaveChangesAsync();
        }
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/order-locks/reconcile"));
        Doc(resp).RootElement.GetProperty("data").GetInt32().Should().BeGreaterThan(0);

        using var scope2 = _factory.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<OmsDbContext>();
        (await db2.OrderLocks.CountAsync(l => l.OrderId == orderId && l.Status == "held")).Should().Be(0);
        var stock = await db2.InventoryStocks.FirstAsync(s => s.ChannelSkuCode == sku && s.WarehouseCode == wh);
        stock.LockedQty.Should().Be(0);
    }

    [Fact]
    public async Task Query_AndSummary_RespectPermissionsAndDataScope()
    {
        var (orderId, sku, _) = await CreateLockedOrder("QRY");
        var list = await _client.SendAsync(Req(HttpMethod.Get, $"/api/order-locks?skuCode={sku}"));
        using var doc = Doc(list);
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        doc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray()
            .Should().Contain(r => r.GetProperty("orderId").GetInt64() == orderId);
        var first = doc.RootElement.GetProperty("data").GetProperty("rows")[0];
        first.GetProperty("remainingSeconds").TryGetInt32(out _).Should().BeTrue();

        var summary = await _client.SendAsync(Req(HttpMethod.Get, "/api/order-locks/summary"));
        Doc(summary).RootElement.GetProperty("data").GetProperty("heldCount").GetInt32().Should().BeGreaterThan(0);

        // editor 只读可查，写操作 403
        (Doc(await _client.SendAsync(Req(HttpMethod.Get, "/api/order-locks", "editor", "2")))
            .RootElement.GetProperty("code").GetInt32()).Should().Be(200);
        var forbidden = await _client.SendAsync(Req(HttpMethod.Post, "/api/order-locks/reconcile", "common", "2"));
        Doc(forbidden).RootElement.GetProperty("code").GetInt32().Should().Be(403);

        // 业务员数据范围：他人订单的锁库不可见
        var sales = Doc(await _client.SendAsync(Req(HttpMethod.Get, "/api/order-locks?status=held",
            "editor,yiyi_sales", "3")));
        sales.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray()
            .Should().OnlyContain(r => r.GetProperty("createdBy").GetInt64() == 3);
    }

    private async Task<long> CreateAllocateRule(string sku, string[] warehouses, string strategy, int priority)
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/inventory/rules", body: new
        {
            ruleName = $"alloc-{sku}", ruleType = "allocate", shopId = (long?)1, channelId = (long?)null,
            priority, isActive = true,
            conditionsJson = JsonSerializer.Serialize(new { skuCodes = new[] { sku } }),
            actionsJson = JsonSerializer.Serialize(new
            { warehousePriority = warehouses, allowMultiWarehouse = true, shortageStrategy = strategy }),
            remark = "test"
        }));
        using var doc = Doc(resp);
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        return doc.RootElement.GetProperty("data").GetProperty("ruleId").GetInt64();
    }

    private async Task UpsertStock(string sku, string wh, int qty)
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/inventory/stocks", body: new
        {
            channelSkuCode = sku, plmProductId = (long?)null, warehouseCode = wh,
            availableQty = qty, lockedQty = 0
        }));
        Doc(resp).RootElement.GetProperty("code").GetInt32().Should().Be(200);
    }
}
