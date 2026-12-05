using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-36 跨境工作台：五区块聚合、库龄分桶、履约时效、渠道库存复用。</summary>
public class CrossBorderDashboardTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public CrossBorderDashboardTests(WmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<JsonElement> ReadData()
    {
        var doc = await (await _client.GetAsync("/api/stats/cross-border")).Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        return doc.RootElement.GetProperty("data");
    }

    [Fact]
    public async Task Dashboard_HasAllFiveBlocks()
    {
        var data = await ReadData();
        data.TryGetProperty("headwayInTransit", out _).Should().BeTrue();
        data.TryGetProperty("exceptions", out _).Should().BeTrue();
        data.TryGetProperty("inventoryAge", out _).Should().BeTrue();
        data.TryGetProperty("fulfillment", out _).Should().BeTrue();
        data.TryGetProperty("stockOverview", out _).Should().BeTrue();
    }

    [Fact]
    public async Task InventoryAge_IsSplitIntoFourBuckets_AndCoversAllInventory()
    {
        var data = await ReadData();
        var buckets = data.GetProperty("inventoryAge").EnumerateArray().ToList();
        buckets.Should().HaveCount(4);
        buckets.Select(x => x.GetProperty("label").GetString()).Should()
            .BeEquivalentTo(new[] { "0-30", "31-60", "61-90", "90+" });
        buckets.Sum(x => x.GetProperty("skuCount").GetInt32()).Should().BeGreaterThan(0);
        buckets.Sum(x => x.GetProperty("quantity").GetDecimal()).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Exceptions_TotalEqualsClearancePlusTracking()
    {
        var ex = (await ReadData()).GetProperty("exceptions");
        var clearance = ex.GetProperty("clearanceOpen").GetInt32();
        var tracking = ex.GetProperty("trackingAlertOpen").GetInt32();
        ex.GetProperty("total").GetInt32().Should().Be(clearance + tracking);
    }

    [Fact]
    public async Task Fulfillment_OnTimePlusLateEqualsDelivered()
    {
        var f = (await ReadData()).GetProperty("fulfillment");
        var onTime = f.GetProperty("onTimeDeliveries").GetInt32();
        var late = f.GetProperty("lateDeliveries").GetInt32();
        var delivered = f.GetProperty("deliveredOrders").GetInt32();
        (onTime + late).Should().Be(delivered);
        delivered.Should().BeLessThanOrEqualTo(f.GetProperty("shippedOrders").GetInt32());
    }

    [Fact]
    public async Task StockOverview_ReusesCrossBorderView_AndKeepsInTransitSeparate()
    {
        var data = await ReadData();
        var rows = data.GetProperty("stockOverview").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        var inTransitRow = rows.Single(x => x.GetProperty("warehouseId").GetInt64() == 4
            && x.GetProperty("stockType").GetString() == "duty_paid");
        inTransitRow.GetProperty("inTransitQty").GetDecimal().Should().Be(800m);
        inTransitRow.GetProperty("availableQty").GetDecimal().Should().Be(0m);
    }
}
