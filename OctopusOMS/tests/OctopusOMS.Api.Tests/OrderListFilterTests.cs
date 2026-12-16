using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>订单列表多条件筛选：关键字/渠道/日期/类型/业务员及其叠加。</summary>
public class OrderListFilterTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public OrderListFilterTests(OmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<(List<JsonElement> Rows, int Total)> GetOrdersAsync(string query)
    {
        var resp = await _client.GetAsync($"/api/order?{query}");
        resp.EnsureSuccessStatusCode();
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data");
        return (data.GetProperty("rows").EnumerateArray().ToList(), data.GetProperty("total").GetInt32());
    }

    private async Task<long> ChannelIdAsync(string code)
    {
        var doc = await _client.GetFromJsonAsync<JsonDocument>("/api/catalog/channels", _json);
        return doc!.RootElement.GetProperty("data").EnumerateArray()
            .First(c => c.GetProperty("channelCode").GetString() == code)
            .GetProperty("channelId").GetInt64();
    }

    [Fact]
    public async Task Keyword_MatchesOrderNoAndCustomer()
    {
        var byNo = await GetOrdersAsync("keyword=EY-LS-CUSTOM");
        byNo.Total.Should().Be(1);
        byNo.Rows[0].GetProperty("externalOrderNo").GetString().Should().Be("EY-LS-CUSTOM-001");

        var byCustomer = await GetOrdersAsync("keyword=" + Uri.EscapeDataString("郭志业"));
        byCustomer.Total.Should().Be(1);
        byCustomer.Rows[0].GetProperty("externalOrderNo").GetString().Should().Be("EY-LS-CUSTOM-001");

        var byPhone = await GetOrdersAsync("keyword=13508409432");
        byPhone.Total.Should().Be(2); // 李百诚两款月度 SKU
    }

    [Fact]
    public async Task ChannelId_FiltersThroughShopRelation()
    {
        var channelId = await ChannelIdAsync("ALIBABA");
        var shopsDoc = await _client.GetFromJsonAsync<JsonDocument>($"/api/catalog/shops?channelId={channelId}", _json);
        var shopIds = shopsDoc!.RootElement.GetProperty("data").EnumerateArray()
            .Select(s => s.GetProperty("shopId").GetInt64()).ToHashSet();

        var result = await GetOrdersAsync($"channelId={channelId}&pageSize=100");
        result.Total.Should().BeGreaterThan(0);
        result.Rows.Should().OnlyContain(r => shopIds.Contains(r.GetProperty("shopId").GetInt64()));
    }

    [Fact]
    public async Task DateRange_IncludesBothEnds()
    {
        var oneDay = await GetOrdersAsync("dateFrom=2026-12-01&dateTo=2026-12-01");
        oneDay.Total.Should().Be(2); // 李百诚两张 12-01 月度单
        oneDay.Rows.Should().OnlyContain(r =>
            r.GetProperty("externalOrderNo").GetString()!.StartsWith("EY-LS-SUB-"));

        var throughCustom = await GetOrdersAsync("dateFrom=2026-12-01&dateTo=2026-12-16&pageSize=100");
        // 种子中还有其他 12 月订单，只校验边界正确 + 目标订单都在，不假设总数。
        var externalNos = throughCustom.Rows.Select(r => r.GetProperty("externalOrderNo").GetString()).ToList();
        externalNos.Should().Contain("EY-LS-CUSTOM-001");
        externalNos.Should().Contain("EY-LS-SUB-QC-001");
        externalNos.Should().Contain("EY-LS-SUB-WO-001");
        throughCustom.Rows.Should().OnlyContain(r =>
            DateTime.Parse(r.GetProperty("orderDate").GetString()!) >= new DateTime(2026, 12, 1)
            && DateTime.Parse(r.GetProperty("orderDate").GetString()!) < new DateTime(2026, 12, 17));
    }

    [Fact]
    public async Task CreatedByAndOrderType_FilterCorrectly()
    {
        var liSi = await GetOrdersAsync("createdBy=3");
        liSi.Total.Should().Be(3);

        var normal = await GetOrdersAsync("orderType=normal&pageSize=100");
        normal.Total.Should().BeGreaterThan(0);
        normal.Rows.Should().OnlyContain(r => r.GetProperty("orderType").GetString() == "normal");
    }

    [Fact]
    public async Task MultipleFilters_CombineWithAnd()
    {
        var combined = await GetOrdersAsync("keyword=EY-LS&status=paid&createdBy=3");
        combined.Total.Should().Be(3);

        var narrowed = await GetOrdersAsync("keyword=EY-LS&status=paid&createdBy=3&dateFrom=2026-12-16");
        narrowed.Total.Should().Be(1);
        narrowed.Rows[0].GetProperty("externalOrderNo").GetString().Should().Be("EY-LS-CUSTOM-001");
    }
}
