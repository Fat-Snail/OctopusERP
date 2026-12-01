using FluentAssertions;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>FR-04 订单规则引擎：合单/拆单/预售/赠品 + 规则 CRUD 验收</summary>
public class OrderRuleTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public OrderRuleTests(OmsTestFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task RuleCrud_InvalidTypeRejected_AndDeleteWorks()
    {
        var invalid = await PostJson("/api/order-rules", new
        {
            ruleName = "非法类型", ruleType = "bogus", shopId = (long?)null, channelId = (long?)null,
            priority = 1, isActive = true, conditionsJson = "{}", actionsJson = "{}"
        });
        Code(invalid).Should().Be(400);

        var id = await CreateRule("CRUD 规则", "gift", "{}",
            "{\"giftSkuCode\":\"GIFT-X\",\"giftProductName\":\"测试赠品\",\"giftQuantity\":1}");
        var list = await GetJson("/api/order-rules?ruleType=gift");
        list.RootElement.GetProperty("data").EnumerateArray()
            .Any(r => r.GetProperty("ruleId").GetInt64() == id).Should().BeTrue();

        var deleted = await _client.DeleteAsync($"/api/order-rules/{id}");
        Code(await Read(deleted)).Should().Be(200);
    }

    [Fact]
    public async Task MergeRule_MergesSameBuyerOrders()
    {
        var buyer = $"合单买家-{Guid.NewGuid():N}";
        var id = await CreateRule("同买家合单", "merge",
            "{\"sameCustomerAddress\":true,\"timeWindowMinutes\":60}", "{}", shopId: 1);
        try
        {
            var first = await CreateOrder(buyer, "13800000001", "上海市合单路 1 号",
                $"MERGE-A-{Guid.NewGuid():N}", 100m);
            var second = await CreateOrder(buyer, "13800000001", "上海市合单路 1 号",
                $"MERGE-B-{Guid.NewGuid():N}", 200m);

            second.GetProperty("orderId").GetInt64().Should().Be(first.GetProperty("orderId").GetInt64());
            second.GetProperty("orderType").GetString().Should().Be("merged");
            // 同 SKU 合单时累加数量，不产生重复明细行
            second.GetProperty("items").GetArrayLength().Should().Be(1);
            second.GetProperty("items").EnumerateArray().First()
                .GetProperty("quantity").GetDecimal().Should().Be(2m);
            second.GetProperty("totalAmount").GetDecimal().Should().Be(300m);
        }
        finally { await DeleteRule(id); }
    }

    [Fact]
    public async Task SplitRule_SplitsByItemCount()
    {
        var ext = $"SPLIT-{Guid.NewGuid():N}";
        var id = await CreateRule("每单 1 个 SKU", "split", "{\"maxItemsPerOrder\":1}", "{}", shopId: 1);
        try
        {
            var resp = await PostJson("/api/order", new
            {
                shopId = 1L, externalOrderNo = ext, customerName = "拆单买家",
                items = new[]
                {
                    new { channelSkuCode = "TB-IPH15PRO-256", productName = "iPhone", spec = "", quantity = 1m, unitPrice = 100m },
                    new { channelSkuCode = "TB-MI14-256", productName = "小米", spec = "", quantity = 1m, unitPrice = 200m }
                }
            });
            Code(resp).Should().Be(200);

            var list = await GetJson("/api/order?shopId=1&pageSize=200");
            var children = list.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray()
                .Where(r => r.GetProperty("externalOrderNo").GetString()!.StartsWith(ext + "-", StringComparison.Ordinal))
                .ToList();
            children.Should().HaveCount(2);
            children.Should().OnlyContain(r => r.GetProperty("orderType").GetString() == "split");
            children.Sum(r => r.GetProperty("totalAmount").GetDecimal()).Should().Be(300m);
            children.Should().OnlyContain(r => r.GetProperty("items").GetArrayLength() == 1);
        }
        finally { await DeleteRule(id); }
    }

    [Fact]
    public async Task PresaleRule_StaysOutOfPendingShipment_UntilActivated()
    {
        var id = await CreateRule("iPhone 预售", "presale",
            "{\"skuCodes\":[\"TB-IPH15PRO-256\"]}", "{}", shopId: 1);
        try
        {
            var order = await CreateOrder("预售买家", "13800000002", "深圳市预售路 2 号",
                $"PRE-{Guid.NewGuid():N}", 9999m);
            var orderId = order.GetProperty("orderId").GetInt64();
            order.GetProperty("status").GetString().Should().Be("presale");

            var paid = await PutJson($"/api/order/{orderId}/pay", new { amount = 9999m });
            Code(paid).Should().Be(200);
            Field(paid, "data").GetProperty("status").GetString().Should().Be("presale");

            var push = await _client.PutAsync($"/api/order/{orderId}/push-wms", null);
            Code(await Read(push)).Should().Be(400);

            var activate = await _client.PutAsync($"/api/order/{orderId}/activate-presale", null);
            var activated = Field(await Read(activate), "data");
            activated.GetProperty("status").GetString().Should().Be("paid");

            var pushAgain = await _client.PutAsync($"/api/order/{orderId}/push-wms", null);
            Code(await Read(pushAgain)).Should().Be(200);
        }
        finally { await DeleteRule(id); }
    }

    [Fact]
    public async Task GiftRule_AddsZeroAmountItem_WithoutChangingOrderTotal()
    {
        var id = await CreateRule("满 500 送笔", "gift",
            "{\"minAmount\":500}",
            "{\"giftSkuCode\":\"GIFT-PEN\",\"giftProductName\":\"章鱼定制笔\",\"giftSpec\":\"黑色\",\"giftQuantity\":2}",
            shopId: 1);
        try
        {
            var order = await CreateOrder("赠品买家", "13800000003", "广州市赠品路 3 号",
                $"GIFT-{Guid.NewGuid():N}", 9999m);
            order.GetProperty("totalAmount").GetDecimal().Should().Be(9999m);
            var gift = order.GetProperty("items").EnumerateArray()
                .Single(i => i.GetProperty("channelSkuCode").GetString() == "GIFT-PEN");
            gift.GetProperty("unitPrice").GetDecimal().Should().Be(0);
            gift.GetProperty("amount").GetDecimal().Should().Be(0);
            gift.GetProperty("quantity").GetDecimal().Should().Be(2);
            gift.GetProperty("isGift").GetBoolean().Should().BeTrue();
        }
        finally { await DeleteRule(id); }
    }

    // ── helpers ───────────────────────────────────────────────────────

    private async Task<long> CreateRule(string name, string type, string conditions, string actions,
        long? shopId = null)
    {
        var resp = await PostJson("/api/order-rules", new
        {
            ruleName = name, ruleType = type, shopId, channelId = (long?)null,
            priority = 100, isActive = true, conditionsJson = conditions, actionsJson = actions
        });
        var doc = Field(resp, "data");
        doc.GetProperty("ruleId").GetInt64().Should().BeGreaterThan(0);
        return doc.GetProperty("ruleId").GetInt64();
    }

    private async Task DeleteRule(long id) => await _client.DeleteAsync($"/api/order-rules/{id}");

    private async Task<JsonElement> CreateOrder(string buyer, string phone, string address, string ext, decimal price)
    {
        var resp = await PostJson("/api/order", new
        {
            shopId = 1L, externalOrderNo = ext, customerName = buyer, customerPhone = phone, shipAddress = address,
            items = new[] { new { channelSkuCode = "TB-IPH15PRO-256", productName = "iPhone", spec = "256GB", quantity = 1m, unitPrice = price } }
        });
        Code(resp).Should().Be(200);
        return Field(resp, "data");
    }

    private async Task<JsonDocument> PostJson(string url, object body) =>
        await Read(await _client.PostAsJsonAsync(url, body, Json));

    private async Task<JsonDocument> PutJson(string url, object body) =>
        await Read(await _client.PutAsJsonAsync(url, body, Json));

    private static async Task<JsonDocument> Read(HttpResponseMessage resp) =>
        (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;

    private async Task<JsonDocument> GetJson(string url) =>
        await Read(await _client.GetAsync(url));

    private static JsonElement Field(JsonDocument doc, string name) => doc.RootElement.GetProperty(name);

    private static int Code(JsonDocument doc) => doc.RootElement.GetProperty("code").GetInt32();
}
