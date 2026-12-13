using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using OctopusWMS.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 通用仓阶段 1：仓类型→能力集映射、流程侧能力门禁、能力目录端点。
/// </summary>
public class WarehouseCapabilityTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public WarehouseCapabilityTests(WmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public void BondedWarehouse_HasCrossBorderCapabilities()
    {
        var caps = WarehouseCapabilities.CapabilitiesOf(WarehouseTypes.Bonded);
        caps.Should().Contain(WarehouseCapabilities.CustomsDeclaration);
        caps.Should().Contain(WarehouseCapabilities.BondedLedger);
        caps.Should().Contain(WarehouseCapabilities.MultiCurrency);
        caps.Should().Contain(WarehouseCapabilities.ReplenishmentTarget);
    }

    [Fact]
    public void DomesticWarehouse_HasNoCrossBorderCapability()
    {
        var caps = WarehouseCapabilities.CapabilitiesOf(WarehouseTypes.Domestic);
        caps.Should().Contain(WarehouseCapabilities.Batch);
        caps.Should().NotContain(WarehouseCapabilities.CustomsDeclaration);
        caps.Should().NotContain(WarehouseCapabilities.BondedLedger);
        caps.Should().NotContain(WarehouseCapabilities.MultiCurrency);
    }

    [Fact]
    public void ForwardAndLineSideWarehouses_HaveTheirSpecificCapabilities()
    {
        WarehouseCapabilities.Has(WarehouseTypes.Forward, WarehouseCapabilities.ForwardReplenish).Should().BeTrue();
        WarehouseCapabilities.Has(WarehouseTypes.LineSide, WarehouseCapabilities.LineSidePull).Should().BeTrue();
        // 前置仓不是跨境仓：不应具备报关能力
        WarehouseCapabilities.Has(WarehouseTypes.Forward, WarehouseCapabilities.CustomsDeclaration).Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("mars_warehouse")]
    public void UnknownWarehouseType_FallsBackToBatchOnly(string? type)
    {
        var caps = WarehouseCapabilities.CapabilitiesOf(type);
        caps.Should().ContainSingle().Which.Should().Be(WarehouseCapabilities.Batch);
        WarehouseCapabilities.Has(type, WarehouseCapabilities.CustomsDeclaration).Should().BeFalse();
    }

    [Fact]
    public void CapabilitiesOf_IsCaseInsensitive()
    {
        var lower = WarehouseCapabilities.CapabilitiesOf("bonded");
        var upper = WarehouseCapabilities.CapabilitiesOf("BONDED");
        upper.Should().BeEquivalentTo(lower);
    }

    [Fact]
    public void ReplenishmentTargetPriority_OrderedOverseasBondedForward()
    {
        var priority = WarehouseCapabilities.ReplenishmentTargetPriority().ToList();
        priority.Should().Contain(WarehouseTypes.Overseas);
        priority.Should().Contain(WarehouseTypes.Bonded);
        priority.Should().Contain(WarehouseTypes.Forward);
        // 顺序确定性：海外仓 → 保税仓 → 前置仓
        priority.IndexOf(WarehouseTypes.Overseas).Should().BeLessThan(priority.IndexOf(WarehouseTypes.Bonded));
        priority.IndexOf(WarehouseTypes.Bonded).Should().BeLessThan(priority.IndexOf(WarehouseTypes.Forward));
        // 非补货目标仓型不在列表内
        priority.Should().NotContain(WarehouseTypes.Domestic);
        priority.Should().NotContain(WarehouseTypes.LineSide);
    }

    [Fact]
    public void CapabilitiesOf_ReturnedSetIsImmutable()
    {
        var caps = WarehouseCapabilities.CapabilitiesOf(WarehouseTypes.Bonded);
        // 返回的是只读集合视图：调用方不能修改全局映射
        caps.Should().BeAssignableTo<IReadOnlySet<string>>();
        var before = WarehouseCapabilities.Has(WarehouseTypes.Bonded, WarehouseCapabilities.CustomsDeclaration);
        before.Should().BeTrue();
    }

    [Fact]
    public async Task CapabilityCatalogEndpoint_ReturnsMappingAndPriority()
    {
        var doc = (await _client.GetFromJsonAsync<JsonDocument>("/api/warehouse/capabilities"))!;
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");

        var capabilities = data.GetProperty("capabilities").EnumerateArray().Select(x => x.GetString()).ToList();
        capabilities.Should().Contain(WarehouseCapabilities.CustomsDeclaration);
        capabilities.Should().Contain(WarehouseCapabilities.ReplenishmentTarget);

        var byType = data.GetProperty("byType");
        byType.GetProperty(WarehouseTypes.Bonded).EnumerateArray().Select(x => x.GetString())
            .Should().Contain(WarehouseCapabilities.BondedLedger);
        byType.GetProperty(WarehouseTypes.Domestic).EnumerateArray().Select(x => x.GetString())
            .Should().NotContain(WarehouseCapabilities.CustomsDeclaration);

        var priority = data.GetProperty("replenishmentTargetPriority").EnumerateArray().Select(x => x.GetString()).ToList();
        priority.Should().Contain(WarehouseTypes.Overseas);
    }
}
