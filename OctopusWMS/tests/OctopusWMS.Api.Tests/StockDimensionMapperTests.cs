using FluentAssertions;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Tests;

public class StockDimensionMapperTests
{
    [Theory]
    [InlineData("available")]
    [InlineData("inspect")]
    [InlineData("defect")]
    [InlineData("return")]
    [InlineData("in_production")]
    public void StockStatuses_AllContainsDomain(string status) =>
        StockStatuses.IsValid(status).Should().BeTrue();

    [Theory]
    [InlineData("duty_paid")]
    [InlineData("bonded")]
    [InlineData("none")]
    public void CustomsStatuses_AllContainsDomain(string status) =>
        CustomsStatuses.IsValid(status).Should().BeTrue();

    [Theory]
    [InlineData("bogus")]
    [InlineData("in_transit")]
    public void UnknownStatuses_AreInvalid(string status) =>
        StockStatuses.IsValid(status).Should().BeFalse();

    [Fact]
    public void EmptyStatus_NormalizesToAvailableLikeStockTypes() =>
        // 与 StockTypes.IsValid 一致：空值 Normalize 后兜底，视为合法。
        StockStatuses.IsValid("").Should().BeTrue();

    [Fact]
    public void Normalize_IsCaseInsensitiveAndTrims()
    {
        StockStatuses.Normalize("  INSPECT ").Should().Be(StockStatuses.Inspect);
        CustomsStatuses.Normalize("BONDED").Should().Be(CustomsStatuses.Bonded);
        StockStatuses.Normalize(null).Should().Be(StockStatuses.Available);
        CustomsStatuses.Normalize(null).Should().Be(CustomsStatuses.None);
    }

    [Theory]
    [InlineData("1210", true)]
    [InlineData("9610", false)]
    [InlineData("9710", false)]
    [InlineData("9810", false)]
    [InlineData("一般贸易", false)]
    [InlineData(null, false)]
    public void IsBondedRegime_Only1210(string? regime, bool expected) =>
        CustomsStatuses.IsBondedRegime(regime).Should().Be(expected);

    [Theory]
    [InlineData("duty_paid", "available", "duty_paid")]
    [InlineData("bonded", "available", "bonded")]
    [InlineData("inspect", "inspect", "none")]
    [InlineData("defect", "defect", "none")]
    [InlineData("return", "return", "none")]
    [InlineData("unknown", "available", "none")]
    [InlineData(null, "available", "duty_paid")]
    public void FromStockType_WithoutRegime_MapsToExpected(
        string? stockType, string expectedQuality, string expectedCustoms)
    {
        var (quality, customs) = StockDimensionMapper.FromStockType(stockType);
        quality.Should().Be(expectedQuality);
        customs.Should().Be(expectedCustoms);
    }

    [Theory]
    [InlineData("inspect", "1210", "bonded")]
    [InlineData("defect", "1210", "bonded")]
    [InlineData("return", "1210", "bonded")]
    [InlineData("inspect", "9610", "none")]
    [InlineData("defect", "9810", "none")]
    public void FromStockType_QualityStock_InfersCustomsFromRegime(
        string stockType, string regime, string expectedCustoms)
    {
        var (_, customs) = StockDimensionMapper.FromStockType(stockType, regime);
        customs.Should().Be(expectedCustoms);
    }

    [Fact]
    public void FromStockType_RegimeDoesNotAffectCustomsTypedStock()
    {
        // 完税/保税是自带监管信息的单值，不受仓库监管方式推断影响。
        StockDimensionMapper.FromStockType("duty_paid", "1210").CustomsStatus
            .Should().Be(CustomsStatuses.DutyPaid);
        StockDimensionMapper.FromStockType("bonded", "9610").CustomsStatus
            .Should().Be(CustomsStatuses.Bonded);
    }

    [Theory]
    [InlineData("inspect", "bonded", "inspect")]
    [InlineData("defect", "duty_paid", "defect")]
    [InlineData("return", "none", "return")]
    [InlineData("in_production", "none", "in_production")]
    [InlineData("available", "bonded", "bonded")]
    [InlineData("available", "duty_paid", "duty_paid")]
    [InlineData("available", "none", "duty_paid")]
    public void ToStockType_QualityFirstThenCustoms(
        string quality, string customs, string expected)
    {
        StockDimensionMapper.ToStockType(quality, customs).Should().Be(expected);
    }

    [Fact]
    public void RoundTrip_CustomsTypedValues_AreStable()
    {
        foreach (var type in new[] { StockTypes.DutyPaid, StockTypes.Bonded })
        {
            var (quality, customs) = StockDimensionMapper.FromStockType(type);
            StockDimensionMapper.ToStockType(quality, customs).Should().Be(type);
            StockDimensionMapper.Matches(type, quality, customs).Should().BeTrue();
        }
    }

    [Fact]
    public void Matches_DetectsDivergedCustomsDimension()
    {
        // 保税不良品是正交后的新状态，旧单值无法表达，Matches 应为 false。
        StockDimensionMapper.Matches("defect", "defect", "bonded").Should().BeFalse();
    }
}
