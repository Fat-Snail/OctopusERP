using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using OctopusWMS.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 通用仓阶段 0.1/0.2：仓类型常量 + 白名单校验 + 规范化。
/// </summary>
public class WarehouseTypeTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public WarehouseTypeTests(WmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Theory]
    [InlineData("domestic")]
    [InlineData("bonded")]
    [InlineData("overseas")]
    [InlineData("fba")]
    [InlineData("3pl")]
    [InlineData("forward")]
    [InlineData("line_side")]
    public void KnownWarehouseTypes_AreValid(string type) =>
        WarehouseTypes.IsValid(type).Should().BeTrue();

    [Theory]
    [InlineData("mars_warehouse")]
    [InlineData("bonded_extra")]
    public void UnknownWarehouseTypes_AreInvalid(string type) =>
        WarehouseTypes.IsValid(type).Should().BeFalse();

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void EmptyWarehouseType_NormalizesToDomestic_AndIsValid(string? type)
    {
        WarehouseTypes.Normalize(type).Should().Be(WarehouseTypes.Domestic);
        WarehouseTypes.IsValid(type).Should().BeTrue();
    }

    [Fact]
    public void Normalize_TrimsAndLowercases_AndDefaultsToDomestic()
    {
        WarehouseTypes.Normalize("  BONDED ").Should().Be(WarehouseTypes.Bonded);
        WarehouseTypes.Normalize(null).Should().Be(WarehouseTypes.Domestic);
        WarehouseTypes.Normalize("   ").Should().Be(WarehouseTypes.Domestic);
    }

    [Fact]
    public void IsValid_IsCaseInsensitive()
    {
        WarehouseTypes.IsValid("OVERSEAS").Should().BeTrue();
        WarehouseTypes.IsValid(" Line_Side ").Should().BeTrue();
    }

    [Fact]
    public async Task CreateWarehouse_WithInvalidType_Returns400()
    {
        var resp = await _client.PostAsJsonAsync("/api/warehouse", new
        {
            warehouseName = "非法类型仓",
            status = "active",
            warehouseType = "mars_warehouse",
        });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        doc.RootElement.GetProperty("msg").GetString().Should().Contain("非法仓类型");
        doc.RootElement.GetProperty("data").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task CreateWarehouse_NormalizesTypeCase()
    {
        var resp = await _client.PostAsJsonAsync("/api/warehouse", new
        {
            warehouseName = "大小写规范化仓",
            status = "active",
            warehouseType = "  BONDED ",
        });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        doc.RootElement.GetProperty("data").GetProperty("warehouseType").GetString()
            .Should().Be(WarehouseTypes.Bonded);
    }

    [Fact]
    public async Task UpdateWarehouse_WithInvalidType_Returns400()
    {
        var create = await _client.PostAsJsonAsync("/api/warehouse", new
        {
            warehouseName = "待更新合法仓",
            status = "active",
            warehouseType = "domestic",
        });
        var createDoc = await create.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var id = createDoc!.RootElement.GetProperty("data").GetProperty("warehouseId").GetInt64();

        var resp = await _client.PutAsJsonAsync("/api/warehouse", new
        {
            warehouseId = id,
            warehouseName = "待更新合法仓",
            status = "active",
            warehouseType = "not_a_warehouse",
        });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
    }

    [Fact]
    public async Task FilterByWarehouseType_IsCaseInsensitive()
    {
        var resp = await _client.GetAsync("/api/warehouse?warehouseType=OVERSEAS");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(x => x.GetProperty("warehouseType").GetString() == WarehouseTypes.Overseas);
    }
}
