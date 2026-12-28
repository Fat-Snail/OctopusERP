using FluentAssertions;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>FR-05 库存分配规则引擎：规则版本/审计、多仓分配锁定、超卖拦截与转预售、WMS 反向同步与渠道回写。</summary>
public class InventoryRuleTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public InventoryRuleTests(OmsTestFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task RuleCrud_VersionIncrements_AndAuditRecordsSnapshots()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var created = await PostJson("/api/inventory/rules", new
        {
            ruleName = $"库存规则-{suffix}", ruleType = "allocate", shopId = (long?)1, channelId = (long?)null,
            priority = 10, isActive = true,
            conditionsJson = "{\"skuCodes\":[]}",
            actionsJson = "{\"warehousePriority\":[\"WH-TEST\"],\"shortageStrategy\":\"block\"}",
            remark = "test"
        });
        Code(created).Should().Be(200);
        var id = Field(created, "data").GetProperty("ruleId").GetInt64();

        var updated = await PutJson($"/api/inventory/rules/{id}", new
        {
            ruleName = $"库存规则-{suffix}-v2", ruleType = "allocate", shopId = (long?)1, channelId = (long?)null,
            priority = 20, isActive = true,
            conditionsJson = "{\"skuCodes\":[]}",
            actionsJson = "{\"warehousePriority\":[\"WH-TEST\"],\"shortageStrategy\":\"presale\"}",
            remark = "v2"
        });
        Code(updated).Should().Be(200);
        Field(updated, "data").GetProperty("version").GetInt32().Should().Be(2);

        var audit = await GetJson($"/api/inventory/rules/{id}/audit");
        var actions = Field(audit, "data").EnumerateArray()
            .Select(x => x.GetProperty("action").GetString()).ToList();
        actions.Should().Contain("create").And.Contain("update");

        Code(await Read(await _client.DeleteAsync($"/api/inventory/rules/{id}"))).Should().Be(200);
        var invalid = await PostJson("/api/inventory/rules", new
        {
            ruleName = "bad", ruleType = "unknown", shopId = (long?)null, channelId = (long?)null,
            priority = 1, isActive = true, conditionsJson = "{}", actionsJson = "{}", remark = ""
        });
        Code(invalid).Should().Be(400);
    }

    [Fact]
    public async Task AllocateRule_LocksStockAcrossWarehouses()
    {
        var sku = $"INV-{Guid.NewGuid():N}";
        var wh1 = $"WH-A-{Guid.NewGuid().ToString("N")[..5]}";
        var wh2 = $"WH-B-{Guid.NewGuid().ToString("N")[..5]}";
        await UpsertStock(sku, wh1, 3);
        await UpsertStock(sku, wh2, 5);

        var ruleId = await CreateAllocateRule(sku, new[] { wh1, wh2 }, "presale", priority: 200);
        try
        {
            // 需求 6 件：WH-A 3 + WH-B 3
            var order = await CreateOrder(sku, 6m);
            Code(order).Should().Be(200);
            var data = Field(order, "data");
            data.GetProperty("status").GetString().Should().Be("created");
            data.GetProperty("warehouseCode").GetString().Should().Be(wh1);
            data.GetProperty("allocationRuleId").GetInt64().Should().Be(ruleId);

            var stocks = await GetJson($"/api/inventory/stocks?skuCode={sku}");
            var rows = Field(stocks, "data").EnumerateArray()
                .ToDictionary(x => x.GetProperty("warehouseCode").GetString()!);
            // 口径统一：AvailableQty 保持物理账面，只累加 LockedQty，避免渠道可售双扣
            rows[wh1].GetProperty("availableQty").GetInt32().Should().Be(3);
            rows[wh1].GetProperty("lockedQty").GetInt32().Should().Be(3);
            rows[wh2].GetProperty("availableQty").GetInt32().Should().Be(5);
            rows[wh2].GetProperty("lockedQty").GetInt32().Should().Be(3);
        }
        finally { await DeleteRule(ruleId); }
    }

    [Fact]
    public async Task ShortageWithPresaleStrategy_DoesNotLockStock_AndOrderBecomesPresale()
    {
        var sku = $"PRE-{Guid.NewGuid():N}";
        var wh = $"WH-P-{Guid.NewGuid().ToString("N")[..5]}";
        await UpsertStock(sku, wh, 1);
        var ruleId = await CreateAllocateRule(sku, new[] { wh }, "presale", priority: 210);
        try
        {
            var order = await CreateOrder(sku, 5m);
            Code(order).Should().Be(200);
            var data = Field(order, "data");
            data.GetProperty("status").GetString().Should().Be("presale");
            data.GetProperty("orderType").GetString().Should().Be("presale");

            var stocks = await GetJson($"/api/inventory/stocks?skuCode={sku}");
            var row = Field(stocks, "data").EnumerateArray().Single();
            row.GetProperty("availableQty").GetInt32().Should().Be(1);
            row.GetProperty("lockedQty").GetInt32().Should().Be(0);
        }
        finally { await DeleteRule(ruleId); }
    }

    [Fact]
    public async Task ShortageWithBlockStrategy_RejectsOrder()
    {
        var sku = $"BLK-{Guid.NewGuid():N}";
        var wh = $"WH-BLK-{Guid.NewGuid().ToString("N")[..5]}";
        await UpsertStock(sku, wh, 1);
        var ruleId = await CreateAllocateRule(sku, new[] { wh }, "block", priority: 220);
        try
        {
            var order = await CreateOrder(sku, 2m);
            Code(order).Should().Be(400);
            Field(order, "msg").GetString().Should().Contain("库存不足");
        }
        finally { await DeleteRule(ruleId); }
    }

    [Fact]
    public async Task WmsStockApply_AndChannelPush_AreWired()
    {
        var sku = $"SYNC-{Guid.NewGuid():N}";
        var wh = $"WH-SYNC-{Guid.NewGuid().ToString("N")[..5]}";

        var applied = await PostJson("/api/inventory/wms/apply", new
        {
            channelSkuCode = sku, warehouseCode = wh, availableQty = 12, plmProductId = (long?)99
        });
        Code(applied).Should().Be(200);

        // sync 规则指定仓库；店铺 6 为 Mock 沙箱渠道，便于验证回写记录
        var rule = await PostJson("/api/inventory/rules", new
        {
            ruleName = $"sync-{sku}", ruleType = "sync", shopId = (long?)6, channelId = (long?)null,
            priority = 300, isActive = true,
            conditionsJson = "{}",
            actionsJson = JsonSerializer.Serialize(new { warehousePriority = new[] { wh } }),
            remark = "test"
        });
        var ruleId = Field(rule, "data").GetProperty("ruleId").GetInt64();
        try
        {
            var pushed = await PostJson("/api/inventory/push/6", new { skuCodes = new[] { sku } });
            Code(pushed).Should().Be(200);
            Field(pushed, "data").EnumerateArray().Single()
                .GetProperty("success").GetBoolean().Should().BeTrue();

            var batches = await GetJson("/api/channel-sync/mock/pushed-stocks");
            var allItems = Field(batches, "data").EnumerateObject()
                .SelectMany(p => p.Value.EnumerateArray()).ToList();
            allItems.Should().Contain(x =>
                x.GetProperty("skuCode").GetString() == sku && x.GetProperty("quantity").GetInt32() == 12);
        }
        finally { await DeleteRule(ruleId); }
    }

    // ── helpers ───────────────────────────────────────────────────────

    private async Task<long> CreateAllocateRule(string sku, string[] warehouses, string strategy, int priority)
    {
        var resp = await PostJson("/api/inventory/rules", new
        {
            ruleName = $"alloc-{sku}", ruleType = "allocate", shopId = (long?)1, channelId = (long?)null,
            priority, isActive = true,
            conditionsJson = JsonSerializer.Serialize(new { skuCodes = new[] { sku } }),
            actionsJson = JsonSerializer.Serialize(new
            {
                warehousePriority = warehouses, allowMultiWarehouse = true, shortageStrategy = strategy
            }),
            remark = "test"
        });
        Code(resp).Should().Be(200);
        return Field(resp, "data").GetProperty("ruleId").GetInt64();
    }

    private Task DeleteRule(long id) => _client.DeleteAsync($"/api/inventory/rules/{id}");

    private async Task UpsertStock(string sku, string wh, int qty)
    {
        var resp = await PostJson("/api/inventory/stocks", new
        {
            channelSkuCode = sku, plmProductId = (long?)null, warehouseCode = wh,
            availableQty = qty, lockedQty = 0
        });
        Code(resp).Should().Be(200);
    }

    private async Task<JsonDocument> CreateOrder(string sku, decimal qty) => await PostJson("/api/order", new
    {
        shopId = 1L, externalOrderNo = $"INV-{Guid.NewGuid():N}", customerName = "库存测试",
        items = new[] { new { channelSkuCode = sku, productName = "test", spec = "", quantity = qty, unitPrice = 10m } }
    });

    private async Task<JsonDocument> PostJson(string url, object body) =>
        await Read(await _client.PostAsJsonAsync(url, body, Json));

    private async Task<JsonDocument> PutJson(string url, object body) =>
        await Read(await _client.PutAsJsonAsync(url, body, Json));

    private static async Task<JsonDocument> Read(HttpResponseMessage resp) =>
        (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;

    private async Task<JsonDocument> GetJson(string url) => await Read(await _client.GetAsync(url));

    private static JsonElement Field(JsonDocument doc, string name) => doc.RootElement.GetProperty(name);

    private static int Code(JsonDocument doc) => doc.RootElement.GetProperty("code").GetInt32();
}
