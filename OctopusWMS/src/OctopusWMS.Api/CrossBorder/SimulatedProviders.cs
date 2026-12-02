using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace OctopusWMS.Api.CrossBorder;

/// <summary>CB-41：确定性假数据 + 可配置失败注入，保证无凭证也能跑通拉单/面单/清关。</summary>
public sealed class SimulatedChannelAdapter(IOptions<CrossBorderOptions> options) : IChannelAdapter
{
    public string Mode => "simulated";

    public Task<IReadOnlyList<CrossBorderOrder>> FetchOrdersAsync(CrossBorderOrderQuery query, CancellationToken ct = default)
    {
        if (options.Value.FailChannel)
            throw new InvalidOperationException("simulated failure injected: channel");

        var platform = string.IsNullOrWhiteSpace(query.Platform) ? "AMAZON" : query.Platform.Trim().ToUpperInvariant();
        var day = DateTime.UtcNow.Date;
        var orders = new List<CrossBorderOrder>
        {
            new(
                $"SIM-{platform}-{day:yyyyMMdd}-001", platform, day.AddHours(9),
                "US", 5000m, "USD",
                new[] { new CrossBorderOrderItem("ASIN-B0CQ-TEST1", 1m, 5000m) }),
            new(
                $"SIM-{platform}-{day:yyyyMMdd}-002", platform, day.AddHours(11),
                "DE", 10000m, "USD",
                new[] { new CrossBorderOrderItem("ASIN-BUNDLE-2", 2m, 5000m) }),
        };
        if (query.Since.HasValue)
            orders = orders.Where(x => x.OrderDate >= query.Since.Value).ToList();
        return Task.FromResult<IReadOnlyList<CrossBorderOrder>>(orders);
    }
}

public sealed class SimulatedShippingProvider(IOptions<CrossBorderOptions> options) : IShippingProvider
{
    public string Mode => "simulated";

    public Task<ShippingLabel> CreateLabelAsync(ShippingRequest request, CancellationToken ct = default)
    {
        if (options.Value.FailShipping)
            throw new InvalidOperationException("simulated failure injected: shipping");

        var tracking = Deterministic.Code("SIM", request.OrderNo + request.DestinationCountry);
        return Task.FromResult(new ShippingLabel(tracking, "SIM-Express", $"sim://label/{tracking}"));
    }
}

public sealed class SimulatedCustomsProvider(IOptions<CrossBorderOptions> options) : ICustomsProvider
{
    public string Mode => "simulated";

    public Task<CustomsDeclarationResult> DeclareAsync(CustomsDeclarationRequest request, CancellationToken ct = default)
    {
        if (options.Value.FailCustoms)
            throw new InvalidOperationException("simulated failure injected: customs");

        var no = Deterministic.Code("CUS", request.OrderNo + request.HsCode);
        return Task.FromResult(new CustomsDeclarationResult(no, "simulated_accepted"));
    }
}

internal static class Deterministic
{
    /// <summary>同一输入恒得同一编码，便于测试断言与演示复现。</summary>
    public static string Code(string prefix, string seed)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        return prefix + Convert.ToHexString(hash)[..10];
    }
}
