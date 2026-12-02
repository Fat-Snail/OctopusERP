using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-13 多仓统一库存视图测试：分账维度、在途单列、筛选。</summary>
public class CrossBorderStockTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public CrossBorderStockTests(WmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task View_ReturnsRowsGroupedByCountryWarehouseAndStockType()
    {
        var data = await ReadData("/api/inventory/cross-border-view");
        var rows = data.GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(x =>
            x.GetProperty("countryCode").GetString()!.Length == 2
            && x.GetProperty("warehouseId").GetInt64() > 0
            && x.GetProperty("stockType").GetString()!.Length > 0);
        // 视图按「国家 + 仓库 + 库存属性」分组：同一仓库允许出现 duty_paid / bonded 两行，
        // 因此按分组键判唯一，而不是按 warehouseId 判唯一。
        var groupKeys = rows.Select(x => (
            Country: x.GetProperty("countryCode").GetString(),
            WarehouseId: x.GetProperty("warehouseId").GetInt64(),
            StockType: x.GetProperty("stockType").GetString())).ToList();
        groupKeys.Distinct().Should().HaveCount(groupKeys.Count);
    }

    [Fact]
    public async Task View_InTransitIsSeparate_AndNotCountedAsAvailable()
    {
        var data = await ReadData("/api/inventory/cross-border-view");
        var row = data.GetProperty("rows").EnumerateArray()
            .Single(x => x.GetProperty("warehouseId").GetInt64() == 4
                      && x.GetProperty("stockType").GetString() == "duty_paid");
        row.GetProperty("inTransitQty").GetDecimal().Should().Be(800m); // HW-DEMO-0001: 500 + 300
        row.GetProperty("availableQty").GetDecimal().Should().Be(0m);   // 在途不进可售
        row.GetProperty("totalQty").GetDecimal().Should().Be(800m);
    }

    [Fact]
    public async Task View_FiltersByCountryAndStockType()
    {
        var cn = await ReadData("/api/inventory/cross-border-view?countryCode=CN");
        cn.GetProperty("rows").EnumerateArray().Should().OnlyContain(x => x.GetProperty("countryCode").GetString() == "CN");

        var bonded = await ReadData("/api/inventory/cross-border-view?stockType=bonded");
        bonded.GetProperty("rows").EnumerateArray().Should().OnlyContain(x => x.GetProperty("stockType").GetString() == "bonded");

        var overseas = await ReadData("/api/inventory/cross-border-view?warehouseType=overseas");
        overseas.GetProperty("rows").EnumerateArray().Should().OnlyContain(x => x.GetProperty("warehouseType").GetString() == "overseas");
    }

    private async Task<JsonElement> ReadData(string url)
    {
        var doc = await (await _client.GetAsync(url)).Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        return doc.RootElement.GetProperty("data");
    }
}
