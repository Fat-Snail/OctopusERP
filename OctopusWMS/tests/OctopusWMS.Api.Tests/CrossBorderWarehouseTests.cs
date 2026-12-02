using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-01 跨境仓域模型测试：仓类型/国家/币种字段 + 筛选 + 存量库列级自愈。</summary>
public class CrossBorderWarehouseTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public CrossBorderWarehouseTests(WmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task GetWarehouseList_ReturnsCrossBorderFields()
    {
        var resp = await _client.GetAsync("/api/warehouse");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var data = doc!.RootElement.GetProperty("data");
        var rows = data.GetProperty("rows").EnumerateArray().ToList();
        var us = rows.First(x => x.GetProperty("warehouseCode").GetString() == "WH-US01");
        us.GetProperty("warehouseType").GetString().Should().Be("overseas");
        us.GetProperty("countryCode").GetString().Should().Be("US");
        us.GetProperty("currencyCode").GetString().Should().Be("USD");
        us.GetProperty("timeZone").GetString().Should().Be("America/Los_Angeles");
        us.GetProperty("customsRegime").GetString().Should().Be("9610");
    }

    [Fact]
    public async Task FilterByWarehouseType_ReturnsOnlyMatching()
    {
        var resp = await _client.GetAsync("/api/warehouse?warehouseType=bonded");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var rows = doc!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        foreach (var row in rows)
            row.GetProperty("warehouseType").GetString().Should().Be("bonded");
    }

    [Fact]
    public async Task FilterByCountryCode_ReturnsOnlyMatching()
    {
        var resp = await _client.GetAsync("/api/warehouse?countryCode=US");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var rows = doc!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        foreach (var row in rows)
            row.GetProperty("countryCode").GetString().Should().Be("US");
    }

    [Fact]
    public async Task CreateOverseasWarehouse_AppliesCrossBorderDefaults()
    {
        var resp = await _client.PostAsJsonAsync("/api/warehouse", new
        {
            warehouseName = "欧洲海外仓",
            address = "Germany",
            status = "active",
            warehouseType = "overseas",
            countryCode = "DE",
            currencyCode = "EUR"
        });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var data = doc!.RootElement.GetProperty("data");
        data.GetProperty("warehouseType").GetString().Should().Be("overseas");
        data.GetProperty("countryCode").GetString().Should().Be("DE");
        data.GetProperty("currencyCode").GetString().Should().Be("EUR");
    }

    [Fact]
    public async Task CreateDomesticWarehouse_AppliesDefaults()
    {
        var resp = await _client.PostAsJsonAsync("/api/warehouse", new
        {
            warehouseName = "默认测试仓",
            status = "active"
        });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var data = doc!.RootElement.GetProperty("data");
        data.GetProperty("warehouseType").GetString().Should().Be("domestic");
        data.GetProperty("countryCode").GetString().Should().Be("CN");
        data.GetProperty("currencyCode").GetString().Should().Be("CNY");
    }
}
