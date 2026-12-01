using FluentAssertions;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>FR-08 风控：黑名单拦截、异常规则复核队列、复核放行/驳回。</summary>
public class RiskControlTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public RiskControlTests(OmsTestFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Blacklist_BlocksOrder_AndCanBeRemoved()
    {
        var buyer = $"黑名单买家-{Guid.NewGuid():N}";
        var added = await Post("/api/risk/blacklist", new
        {
            matchType = "buyer", matchValue = buyer, reason = "欺诈", expiresAt = (DateTime?)null
        });
        Code(added).Should().Be(200);
        var id = Data(added).GetProperty("blacklistId").GetInt64();

        var order = await Post("/api/order", new
        {
            shopId = 1L, externalOrderNo = $"BLK-{Guid.NewGuid():N}", customerName = buyer,
            items = new[] { new { channelSkuCode = "TB-IPH15PRO-256", productName = "iPhone", spec = "", quantity = 1m, unitPrice = 100m } }
        });
        Code(order).Should().Be(400);
        Field(order, "msg").GetString().Should().Contain("风控拦截");

        var removed = await _client.DeleteAsync($"/api/risk/blacklist/{id}");
        Code(await Read(removed)).Should().Be(200);
    }

    [Fact]
    public async Task LargeAmountRule_ReviewHold_AndApproveReleasesOrder()
    {
        var ruleId = await CreateRule("大额订单复核", "large_amount", "review", "{\"maxAmount\":500}");
        try
        {
            var ext = $"RISK-{Guid.NewGuid():N}";
            var order = await Post("/api/order", new
            {
                shopId = 1L, externalOrderNo = ext, customerName = "大额买家",
                items = new[] { new { channelSkuCode = "TB-IPH15PRO-256", productName = "iPhone", spec = "", quantity = 1m, unitPrice = 1000m } }
            });
            Code(order).Should().Be(200);
            var orderId = Data(order).GetProperty("orderId").GetInt64();
            Data(order).GetProperty("status").GetString().Should().Be("risk_hold");

            // 风控拦截的订单不能下推 WMS
            var push = await _client.PutAsync($"/api/order/{orderId}/push-wms", null);
            Code(await Read(push)).Should().Be(400);

            var reviews = await Get("/api/risk/reviews?status=pending");
            var review = Data(reviews).EnumerateArray()
                .First(x => x.GetProperty("orderId").GetInt64() == orderId);
            var reviewId = review.GetProperty("reviewId").GetInt64();

            var approved = await Post($"/api/risk/reviews/{reviewId}/approve", new { note = "已核实" });
            Code(approved).Should().Be(200);

            var released = await Get($"/api/order/{orderId}");
            Data(released).GetProperty("status").GetString().Should().Be("created");
            // 放行后仍需支付才能下推 WMS
            var paid = await _client.PutAsJsonAsync($"/api/order/{orderId}/pay", new { amount = 1000m });
            Code(await Read(paid)).Should().Be(200);
            var pushAgain = await _client.PutAsync($"/api/order/{orderId}/push-wms", null);
            Code(await Read(pushAgain)).Should().Be(200);
        }
        finally { await _client.DeleteAsync($"/api/risk/rules/{ruleId}"); }
    }

    [Fact]
    public async Task BlockAction_RejectsLargeOrderDirectly()
    {
        var ruleId = await CreateRule("大额订单直接拦截", "large_amount", "block", "{\"maxAmount\":500}");
        try
        {
            var order = await Post("/api/order", new
            {
                shopId = 1L, externalOrderNo = $"BLK2-{Guid.NewGuid():N}", customerName = "大额买家2",
                items = new[] { new { channelSkuCode = "TB-IPH15PRO-256", productName = "iPhone", spec = "", quantity = 1m, unitPrice = 1000m } }
            });
            Code(order).Should().Be(400);
            Field(order, "msg").GetString().Should().Contain("风控拦截");
        }
        finally { await _client.DeleteAsync($"/api/risk/rules/{ruleId}"); }
    }

    [Fact]
    public async Task CrossRegionRule_HoldsOrder_AndRejectCancels()
    {
        var ruleId = await CreateRule("异地订单复核", "cross_region", "review",
            "{\"allowedRegions\":[\"上海\",\"北京\"]}");
        try
        {
            var order = await Post("/api/order", new
            {
                shopId = 1L, externalOrderNo = $"CR-{Guid.NewGuid():N}", customerName = "异地买家",
                shipAddress = "广东省深圳市南山区",
                items = new[] { new { channelSkuCode = "TB-IPH15PRO-256", productName = "iPhone", spec = "", quantity = 1m, unitPrice = 100m } }
            });
            Code(order).Should().Be(200);
            var orderId = Data(order).GetProperty("orderId").GetInt64();
            Data(order).GetProperty("status").GetString().Should().Be("risk_hold");

            var reviews = await Get("/api/risk/reviews?status=pending");
            var reviewId = Data(reviews).EnumerateArray()
                .First(x => x.GetProperty("orderId").GetInt64() == orderId)
                .GetProperty("reviewId").GetInt64();

            var rejected = await Post($"/api/risk/reviews/{reviewId}/reject", new { note = "高风险地区" });
            Code(rejected).Should().Be(200);

            var cancelled = await Get($"/api/order/{orderId}");
            Data(cancelled).GetProperty("status").GetString().Should().Be("cancelled");
        }
        finally { await _client.DeleteAsync($"/api/risk/rules/{ruleId}"); }
    }

    [Fact]
    public async Task InvalidRuleConfig_IsRejected()
    {
        var invalidType = await Post("/api/risk/rules", new
        {
            ruleName = "非法类型", ruleType = "bogus", shopId = (long?)null, priority = 1,
            isActive = true, action = "review", conditionsJson = "{}"
        });
        Code(invalidType).Should().Be(400);

        var invalidAction = await Post("/api/risk/rules", new
        {
            ruleName = "非法动作", ruleType = "large_amount", shopId = (long?)null, priority = 1,
            isActive = true, action = "bogus", conditionsJson = "{}"
        });
        Code(invalidAction).Should().Be(400);
    }

    // ── helpers ───────────────────────────────────────────────────────

    private async Task<long> CreateRule(string name, string type, string action, string conditions)
    {
        var resp = await Post("/api/risk/rules", new
        {
            ruleName = name, ruleType = type, shopId = (long?)1, priority = 200,
            isActive = true, action, conditionsJson = conditions
        });
        Code(resp).Should().Be(200);
        return Data(resp).GetProperty("ruleId").GetInt64();
    }

    private async Task<JsonDocument> Post(string url, object body)
    {
        var resp = await _client.PostAsJsonAsync(url, body, Json);
        return (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
    }

    private async Task<JsonDocument> Get(string url)
    {
        var resp = await _client.GetAsync(url);
        return (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
    }

    private static async Task<JsonDocument> Read(HttpResponseMessage resp) =>
        (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;

    private static JsonElement Data(JsonDocument doc) => doc.RootElement.GetProperty("data");
    private static JsonElement Field(JsonDocument doc, string name) => doc.RootElement.GetProperty(name);
    private static int Code(JsonDocument doc) => doc.RootElement.GetProperty("code").GetInt32();
}
