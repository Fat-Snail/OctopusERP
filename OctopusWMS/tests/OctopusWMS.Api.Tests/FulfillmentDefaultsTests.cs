using FluentAssertions;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 阶段 0.3：履约打分兜底口径统一为「仓型 × 目的国」。
/// 这些是配置缺失时的演示兜底值，不是业务真实口径。
/// </summary>
public class FulfillmentDefaultsTests
{
    [Theory]
    [InlineData(WarehouseTypes.Overseas, "US", 2)]
    [InlineData(WarehouseTypes.Overseas, "DE", 2)]
    [InlineData(WarehouseTypes.Bonded, "CN", 2)]
    [InlineData(WarehouseTypes.Bonded, "US", 7)]
    [InlineData(WarehouseTypes.Domestic, "CN", 2)]
    [InlineData(WarehouseTypes.Domestic, "US", 12)]
    [InlineData(WarehouseTypes.Forward, "US", 12)]
    public void LeadTimeDays_UnifiedDimension(string warehouseType, string destination, int expected) =>
        FulfillmentDefaults.LeadTimeDays(warehouseType, destination).Should().Be(expected);

    [Theory]
    [InlineData(WarehouseTypes.Overseas, "US", 25)]
    [InlineData(WarehouseTypes.Bonded, "DE", 12)]
    [InlineData(WarehouseTypes.Forward, "US", 40)]
    public void ShippingCost_UnifiedDimension(string warehouseType, string destination, decimal expected) =>
        FulfillmentDefaults.ShippingCost(warehouseType, destination).Should().Be(expected);

    [Theory]
    [InlineData(WarehouseTypes.Overseas, "US", 5)]
    [InlineData(WarehouseTypes.Overseas, "DE", 15)]
    [InlineData(WarehouseTypes.Bonded, "US", 8)]
    [InlineData(WarehouseTypes.Forward, "US", 20)]
    public void TaxRate_UnifiedDimension(string warehouseType, string destination, decimal expected) =>
        FulfillmentDefaults.TaxRate(warehouseType, destination).Should().Be(expected);

    [Fact]
    public void AllThree_AreCaseInsensitiveOnDestination()
    {
        FulfillmentDefaults.TaxRate(WarehouseTypes.Overseas, "us").Should().Be(5);
        FulfillmentDefaults.LeadTimeDays(WarehouseTypes.Domestic, "cn").Should().Be(2);
        FulfillmentDefaults.ShippingCost(WarehouseTypes.Bonded, "de").Should().Be(12);
    }
}
