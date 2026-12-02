using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// CB-19 履约路由规则：
/// 按目的国命中规则打分选仓 → 无候选仓明确返回 → 规则变更留审计。
/// </summary>
public class FulfillmentRouteTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public FulfillmentRouteTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static async Task<JsonElement> Data(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        return doc.RootElement.GetProperty("data");
    }

    [Fact]
    public async Task Route_USOrder_HitsOverseasWarehouse_AndAudits()
    {
        var resp = await _client.PostAsJsonAsync("/api/fulfillment/route",
            new { orderNo = "CB19-US-0001", destinationCountry = "US", requiredQty = 1m });
        var data = await Data(resp);

        data.GetProperty("result").GetString().Should().Be("matched");
        data.GetProperty("ruleName").GetString().Should().Contain("美国订单优先海外仓");
        data.GetProperty("warehouseName").GetString().Should().NotBeNullOrEmpty();
        data.GetProperty("candidates").EnumerateArray().Should().NotBeEmpty();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var audit = db.FulfillmentAudits.First(x => x.OrderNo == "CB19-US-0001");
        audit.Result.Should().Be("matched");
        audit.SelectedWarehouseId.Should().NotBeNull();
        audit.CandidatesJson.Should().Contain("WarehouseId");
    }

    [Fact]
    public async Task Route_NoRule_ReturnsNoRuleExplicitly()
    {
        var resp = await _client.PostAsJsonAsync("/api/fulfillment/route",
            new { orderNo = "CB19-XX-0001", destinationCountry = "XX", requiredQty = 1m });
        var data = await Data(resp);
        data.GetProperty("result").GetString().Should().Be("no_rule");
        data.GetProperty("warehouseId").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Route_InsufficientStock_ReturnsNoCandidate()
    {
        // 通配规则：美国海外仓有货，但需求量远超可售 → no_candidate
        var resp = await _client.PostAsJsonAsync("/api/fulfillment/route",
            new { orderNo = "CB19-US-BIG", destinationCountry = "US", requiredQty = 999999m });
        var data = await Data(resp);
        data.GetProperty("result").GetString().Should().Be("no_candidate");
        data.GetProperty("warehouseId").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task RuleChange_IsAudited()
    {
        // 新建规则后应有 created 审计
        var createResp = await _client.PostAsJsonAsync("/api/fulfillment/rules", new
        {
            ruleName = "CB19 测试规则", destinationCountry = "FR", warehouseType = "overseas",
            priority = 10, weightLeadTime = 50, weightShippingCost = 30, weightTax = 20,
            minAvailableQty = 1m, isActive = "1", remark = "测试",
        });
        var created = await Data(createResp);
        long ruleId = created.GetProperty("ruleId").GetInt64();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.FulfillmentAudits.Any(x => x.OrderNo == $"RULE-{ruleId}" && x.Result == "created").Should().BeTrue();
    }
}
