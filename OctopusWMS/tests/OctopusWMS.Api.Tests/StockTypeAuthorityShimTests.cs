using FluentAssertions;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 阶段 3.5.3：StockTypes 降级为 StockTypeAuthority 的兼容 shim。
/// 验证 ①shim 与权威类行为完全一致（50 处既有引用零改动的契约）；
/// ②FIX-09 头程权威口径不回归；③单值/双维度两条路径同源。
/// </summary>
public class StockTypeAuthorityShimTests
{
    // ── ① shim 等价性：常量 ──
    [Fact]
    public void Shim_Constants_MatchAuthority()
    {
        // shim 常量必须是权威类的编译期别名，逐字一致。
        StockTypes.DutyPaid.Should().Be(StockTypeAuthority.DutyPaid).And.Be("duty_paid");
        StockTypes.Bonded.Should().Be(StockTypeAuthority.Bonded).And.Be("bonded");
        StockTypes.Inspect.Should().Be(StockTypeAuthority.Inspect).And.Be("inspect");
        StockTypes.Defect.Should().Be(StockTypeAuthority.Defect).And.Be("defect");
        StockTypes.Return.Should().Be(StockTypeAuthority.Return).And.Be("return");
        StockTypes.Unknown.Should().Be(StockTypeAuthority.Unknown).And.Be("unknown");
    }

    [Fact]
    public void Shim_All_IsSameSetAsAuthority()
    {
        StockTypes.All.Should().BeEquivalentTo(StockTypeAuthority.All);
        // 显式共享同一实例：避免 shim 与新权威类各自演化出不同白名单。
        ReferenceEquals(StockTypes.All, StockTypeAuthority.All).Should().BeTrue();
        StockTypes.All.Should().NotContain(StockTypes.Unknown, "unknown 不进白名单");
    }

    // ── ① shim 等价性：方法 ──
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("BONDED")]
    [InlineData(" Inspect ")]
    [InlineData("fob")]
    [InlineData("unknown")]
    public void Shim_NormalizeAndIsValid_DelegateToAuthority(string? input)
    {
        StockTypes.Normalize(input).Should().Be(StockTypeAuthority.Normalize(input));
        StockTypes.IsValid(input).Should().Be(StockTypeAuthority.IsValid(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("fob")]
    [InlineData(" BONDED ")]
    [InlineData("unknown")]
    public void Shim_NormalizeForHeadway_DelegatesToAuthority(string? input) =>
        StockTypes.NormalizeForHeadway(input).Should().Be(StockTypeAuthority.NormalizeForHeadway(input));

    // ── ② FIX-09 权威口径：不回归 ──
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("fob")]
    [InlineData("unknown")]
    [InlineData("in_transit")]
    public void Headway_UnspecifiedOrInvalid_NeverDefaultsToDutyPaid(string? input) =>
        StockTypeAuthority.NormalizeForHeadway(input).Should().Be(StockTypeAuthority.Unknown);

    [Fact]
    public void Headway_ValidValue_IsNormalizedNotDefaulted()
    {
        StockTypeAuthority.NormalizeForHeadway(" BONDED ").Should().Be("bonded");
        StockTypeAuthority.NormalizeForHeadway("duty_paid").Should().Be("duty_paid");
        // 普通 Normalize 的兜底语义保持不变，避免影响其它 50 处引用。
        StockTypeAuthority.Normalize(null).Should().Be(StockTypeAuthority.DutyPaid);
    }

    // ── ③ 单值/双维度两条路径同源 ──
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("fob")]
    [InlineData("unknown")]
    [InlineData("bonded")]
    [InlineData(" BONDED ")]
    [InlineData("inspect")]
    public void NormalizeHeadway_DualDimension_MatchesSingleValueAuthority(string? input)
    {
        var single = StockTypeAuthority.NormalizeForHeadway(input);
        var (quality, customs) = StockDimensionMapper.NormalizeHeadway(input);
        var expected = StockDimensionMapper.FromStockType(single);
        quality.Should().Be(expected.StockStatus);
        customs.Should().Be(expected.CustomsStatus);

        // 未声明/非法 → (available, none)，绝不默认完税。
        if (single == StockTypeAuthority.Unknown)
        {
            quality.Should().Be(StockStatuses.Available);
            customs.Should().Be(CustomsStatuses.None);
        }
    }
}
