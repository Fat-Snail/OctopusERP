using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 跨境栏目「有种子数据却显示暂无数据」的回归门禁。
///
/// 五个列表端点的 data 是 { rows, total }，前端必须解包 rows 再交给表格；
/// 这里同时守住后端契约（有数据）和前端依赖的形状（rows 是数组）。
/// 另外三处商品列必须带 PlmProductId，否则商品详情抽屉无法打开。
/// </summary>
public class CrossBorderListContractTests : IClassFixture<WmsTestFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;

    public CrossBorderListContractTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    public static TheoryData<string> ListEndpoints => new()
    {
        "/api/packing/lists",
        "/api/packing/bills",
        "/api/serials",
        "/api/serials/orders",
        "/api/customs-documents",
    };

    [Theory]
    [MemberData(nameof(ListEndpoints))]
    public async Task SeededLists_ReturnRowsArray_NotBareArray(string endpoint)
    {
        using var doc = (await _client.GetFromJsonAsync<JsonDocument>(endpoint, Json))!;
        var root = doc.RootElement;

        root.GetProperty("code").GetInt32().Should().Be(200, endpoint);
        var data = root.GetProperty("data");
        // 前端 ApiResponse<{ rows: T[]; total: number }> 依赖这个形状。
        var rows = data.GetProperty("rows");
        rows.ValueKind.Should().Be(JsonValueKind.Array, endpoint);
        rows.GetArrayLength().Should().BeGreaterThan(0, $"{endpoint} 应有演示数据");
        data.GetProperty("total").GetInt32().Should().Be(rows.GetArrayLength(), endpoint);
    }

    [Fact]
    public void ProductColumns_HavePlmIds_ForDetailDrawer()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();

        db.CustomsProducts.Count(x => x.PlmProductId > 0).Should().BeGreaterThan(0, "商品跨境档案");
        db.BondedLedgers.Count(x => x.PlmProductId > 0).Should().BeGreaterThan(0, "库存流水账");
        db.ReplenishmentSuggestions.Count(x => x.PlmProductId > 0).Should().BeGreaterThan(0, "补货建议");

        // 业务键必须指向真实 PLM 主数据，否则抽屉会降级为「商品不可用」。
        var plmIds = DemoPlmCatalog.All.Select(x => x.ProductId).ToHashSet();
        db.CustomsProducts.Select(x => x.PlmProductId).Should().OnlyContain(x => plmIds.Contains(x));
        db.ReplenishmentSuggestions.Select(x => x.PlmProductId!.Value).Should().OnlyContain(x => plmIds.Contains(x));
    }
}
