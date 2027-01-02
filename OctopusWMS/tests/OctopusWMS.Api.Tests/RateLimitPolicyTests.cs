using System.Net;
using FluentAssertions;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 限流分桶回归：内部/签名机器接口使用独立配额，不被浏览器 100 次/分钟/IP 的桶挤占。
/// 背景：独立站同步一轮要拉 60+ 个商品的签名库存明细，若与业务接口共享配额会互相 429。
/// </summary>
public class RateLimitPolicyTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;

    public RateLimitPolicyTests(WmsTestFactory factory) => _factory = factory;

    [Fact]
    public async Task InternalSignedEndpoints_UseSeparateQuota_NotCappedAt100PerMinute()
    {
        var client = _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        // 签名库存明细（独立站同步实际调用的接口）：先跑满浏览器 100 次/分钟的额度
        for (var i = 0; i < 105; i++)
        {
            var web = await client.GetAsync("/api/warehouse");
            if (web.StatusCode == HttpStatusCode.TooManyRequests)
                break;
        }

        // 内部接口仍应放行（未带签名 -> 401，但绝不能是 429）
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 10; i++)
            codes.Add((await client.GetAsync("/api/inventory/by-product/20014/detail")).StatusCode);

        codes.Should().NotContain(HttpStatusCode.TooManyRequests,
            "内部/签名接口使用独立配额，不应受业务接口 100 次/分钟限流影响");
    }
}
