using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>P0：锁库凭证落库、口径统一（不双扣）、事件流水与预售不锁库。</summary>
public class OrderLockTests : IClassFixture<OmsTestFactory>
{
    private readonly OmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public OrderLockTests(OmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task CreateOrder_WithAllocation_WritesHeldLocksAndEvents_WithoutDoubleDeduction()
    {
        var sku = $"LCK-{Guid.NewGuid():N}";
        var wh = $"WH-LCK-{Guid.NewGuid().ToString("N")[..5]}";
        await UpsertStock(sku, wh, 10);
        var ruleId = await CreateAllocateRule(sku, [wh], "block", 230);
        try
        {
            var resp = await PostJson("/api/order", new
            {
                shopId = 1L, externalOrderNo = $"LCK-{Guid.NewGuid():N}", customerName = "锁库测试",
                items = new[] { new { channelSkuCode = sku, productName = "test", spec = "", quantity = 4m, unitPrice = 10m } }
            });
            Field(resp, "code").GetInt32().Should().Be(200, Field(resp, "msg").GetString());
            var orderId = Field(resp, "data").GetProperty("orderId").GetInt64();

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OctopusOMS.Api.Persistence.OmsDbContext>();
            var locks = await db.OrderLocks.Where(l => l.OrderId == orderId).ToListAsync();
            locks.Should().HaveCount(1);
            locks[0].Status.Should().Be("held");
            locks[0].Quantity.Should().Be(4);
            locks[0].ChannelSkuCode.Should().Be(sku);
            locks[0].WarehouseCode.Should().Be(wh);
            locks[0].OrderItemId.Should().BeGreaterThan(0);
            locks[0].ExpiresAt.Should().NotBeNull();
            locks[0].ExpiresAt!.Value.Should().BeAfter(DateTime.UtcNow.AddMinutes(20));

            var events = await db.OrderLockEvents.Where(e => e.LockId == locks[0].LockId).ToListAsync();
            events.Should().ContainSingle(e => e.Action == "lock" && e.ToStatus == "held");

            var stock = await db.InventoryStocks.FirstAsync(s => s.ChannelSkuCode == sku && s.WarehouseCode == wh);
            stock.AvailableQty.Should().Be(10);
            stock.LockedQty.Should().Be(4);
        }
        finally { await _client.DeleteAsync($"/api/inventory/rules/{ruleId}"); }
    }

    [Fact]
    public async Task PresaleOrder_CreatesNoLocks_AndDoesNotChangeStock()
    {
        var sku = $"LPR-{Guid.NewGuid():N}";
        var wh = $"WH-LPR-{Guid.NewGuid().ToString("N")[..5]}";
        await UpsertStock(sku, wh, 1);
        var ruleId = await CreateAllocateRule(sku, [wh], "presale", 240);
        try
        {
            var resp = await PostJson("/api/order", new
            {
                shopId = 1L, externalOrderNo = $"LPR-{Guid.NewGuid():N}", customerName = "预售测试",
                items = new[] { new { channelSkuCode = sku, productName = "test", spec = "", quantity = 5m, unitPrice = 10m } }
            });
            Field(resp, "code").GetInt32().Should().Be(200);
            Field(resp, "data").GetProperty("status").GetString().Should().Be("presale");
            var orderId = Field(resp, "data").GetProperty("orderId").GetInt64();

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OctopusOMS.Api.Persistence.OmsDbContext>();
            (await db.OrderLocks.CountAsync(l => l.OrderId == orderId)).Should().Be(0);
            var stock = await db.InventoryStocks.FirstAsync(s => s.ChannelSkuCode == sku && s.WarehouseCode == wh);
            stock.LockedQty.Should().Be(0);
        }
        finally { await _client.DeleteAsync($"/api/inventory/rules/{ruleId}"); }
    }

    private async Task<long> CreateAllocateRule(string sku, string[] warehouses, string strategy, int priority)
    {
        var resp = await PostJson("/api/inventory/rules", new
        {
            ruleName = $"alloc-{sku}", ruleType = "allocate", shopId = (long?)1, channelId = (long?)null,
            priority, isActive = true,
            conditionsJson = JsonSerializer.Serialize(new { skuCodes = new[] { sku } }),
            actionsJson = JsonSerializer.Serialize(new
            { warehousePriority = warehouses, allowMultiWarehouse = true, shortageStrategy = strategy }),
            remark = "test"
        });
        Field(resp, "code").GetInt32().Should().Be(200);
        return Field(resp, "data").GetProperty("ruleId").GetInt64();
    }

    private async Task UpsertStock(string sku, string wh, int qty)
    {
        var resp = await PostJson("/api/inventory/stocks", new
        {
            channelSkuCode = sku, plmProductId = (long?)null, warehouseCode = wh,
            availableQty = qty, lockedQty = 0
        });
        Field(resp, "code").GetInt32().Should().Be(200);
    }

    private async Task<JsonDocument> PostJson(string url, object body) =>
        (await _client.PostAsJsonAsync(url, body, Json)) is var r
            ? (await r.Content.ReadFromJsonAsync<JsonDocument>(Json))!
            : null!;

    private static JsonElement Field(JsonDocument doc, string name) => doc.RootElement.GetProperty(name);
}
