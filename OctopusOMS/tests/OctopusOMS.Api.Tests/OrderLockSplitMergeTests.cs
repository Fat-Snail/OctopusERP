using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusOMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>P1：拆合单锁库凭证转移、SKU×仓守恒、血缘与事件串联。</summary>
public class OrderLockSplitMergeTests : IClassFixture<OmsTestFactory>
{
    private readonly OmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public OrderLockSplitMergeTests(OmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private long CreateOrderWithLocks(string tag, params (string sku, int qty, decimal price, int lockQty)[] items)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var now = DateTime.UtcNow;
        var o = new OmsOrder
        {
            OrderNo = $"OMS-LOCK-{tag}-{Guid.NewGuid():N}"[..24],
            ShopId = 1, ChannelId = 1,
            ExternalOrderNo = $"LOCK-{tag}-{Guid.NewGuid():N}"[..28],
            CustomerName = "锁库转移买家", CustomerPhone = "13900002222",
            ShipAddress = "上海市浦东新区芳甸路 1099 号",
            Currency = "CNY", Status = "created", WarehouseCode = "WH-SH-01",
            OrderDate = now, CreatedBy = 1, CreatedAt = now, UpdatedAt = now,
        };
        foreach (var (sku, qty, price, lockQty) in items)
        {
            var item = new OmsOrderItem
            {
                ChannelSkuCode = sku, ProductName = sku, Quantity = qty,
                UnitPrice = price, Amount = qty * price,
            };
            o.Items.Add(item);
        }
        o.TotalAmount = o.Items.Sum(i => i.Amount);
        db.Orders.Add(o);
        db.SaveChanges();
        foreach (var item in o.Items.ToList())
        {
            var lockQty = items.First(x => x.sku == item.ChannelSkuCode).lockQty;
            db.OrderLocks.Add(new OmsOrderLock
            {
                OrderId = o.OrderId, OrderItemId = item.ItemId, OrderNo = o.OrderNo,
                ChannelSkuCode = item.ChannelSkuCode, WarehouseCode = "WH-SH-01", Quantity = lockQty,
                Status = "held", LockedAt = now, ExpiresAt = now.AddMinutes(30),
            });
        }
        db.SaveChanges();
        return o.OrderId;
    }

    [Fact]
    public async Task Merge_TransfersLocksWithLineageAndEvents_ConservesSkuByWarehouse()
    {
        var sku = $"MLK-{Guid.NewGuid():N}";
        var a = CreateOrderWithLocks("MA", (sku, 2, 30m, 2));
        var b = CreateOrderWithLocks("MB", (sku, 3, 30m, 3));

        var resp = await _client.PostAsJsonAsync("/api/order/merge",
            new { orderIds = new[] { a, b }, reason = "锁库转移测试", clientRequestId = $"MLK-{Guid.NewGuid():N}" }, Json);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200, doc.RootElement.GetProperty("msg").GetString());
        var targetId = doc.RootElement.GetProperty("data")[0].GetProperty("orderId").GetInt64();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var locks = await db.OrderLocks.Where(l => new[] { a, b, targetId }.Contains(l.OrderId)).ToListAsync();
        locks.Where(l => new[] { a, b }.Contains(l.OrderId) && l.OrderId != targetId)
            .Should().OnlyContain(l => l.Status == "transferred");
        var held = locks.Where(l => l.OrderId == targetId && l.Status == "held").ToList();
        held.Should().NotBeEmpty();
        held.Should().OnlyContain(l => l.ChannelSkuCode == sku);
        held.Sum(l => l.Quantity).Should().Be(5);
        held.Should().OnlyContain(l => l.SourceOperationId != null && l.SourceOperationId.StartsWith("MERGE-")
            && l.ParentLockId.HasValue);
        (await db.OrderLockEvents.CountAsync(e => held.Select(h => h.LockId).Contains(e.LockId)
            && e.Action == "lock" && e.SourceOperationId == held[0].SourceOperationId)).Should().Be(held.Count);
        var lineage = await db.OrderLineages.FirstAsync(l => l.ResultOrderIds.Contains(targetId.ToString()));
        lineage.SnapshotJson.Should().Contain("\"locks\"");
    }

    [Fact]
    public async Task Split_TransfersLocksToChildren_ConservesSkuByWarehouse()
    {
        var sku1 = $"SLK1-{Guid.NewGuid():N}";
        var sku2 = $"SLK2-{Guid.NewGuid():N}";
        var parent = CreateOrderWithLocks("SP", (sku1, 2, 20m, 2), (sku2, 3, 30m, 3));

        OmsOrder source;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
            source = db.Orders.AsNoTracking().Include(o => o.Items).First(o => o.OrderId == parent);
        }
        var g1 = source.Items.Single(i => i.ChannelSkuCode == sku1).ItemId;
        var g2 = source.Items.Single(i => i.ChannelSkuCode == sku2).ItemId;

        var resp = await _client.PostAsJsonAsync($"/api/order/{parent}/split",
            new { groups = new[] { new { itemIds = new[] { g1 } }, new { itemIds = new[] { g2 } } },
                reason = "锁库拆分测试", clientRequestId = $"SLK-{Guid.NewGuid():N}" }, Json);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200, doc.RootElement.GetProperty("msg").GetString());
        var children = doc.RootElement.GetProperty("data").EnumerateArray()
            .Select(x => x.GetProperty("orderId").GetInt64()).ToList();
        children.Should().HaveCount(2);

        using var scope2 = _factory.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<OmsDbContext>();
        (await db2.OrderLocks.CountAsync(l => l.OrderId == parent && l.Status == "transferred")).Should().Be(2);
        var held = await db2.OrderLocks.Where(l => children.Contains(l.OrderId) && l.Status == "held").ToListAsync();
        held.Should().HaveCount(2);
        held.Single(l => l.ChannelSkuCode == sku1).Quantity.Should().Be(2);
        held.Single(l => l.ChannelSkuCode == sku2).Quantity.Should().Be(3);
        held.Should().OnlyContain(l => l.ParentLockId.HasValue && l.SourceOperationId != null
            && l.SourceOperationId.StartsWith("SPLIT-"));
    }
}
