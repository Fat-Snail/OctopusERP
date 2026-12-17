using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using OctopusCommon.Security;

namespace OctopusWMS.Api.Tests;

/// <summary>YE-28 齐套内部接口：X-Internal-Secret 鉴权 + 真实 SKU 齐套数据返回。</summary>
public class InternalKittingEndpointTests
{
    private static HttpClient Client(out WmsTestFactory factory)
    {
        factory = new WmsTestFactory();
        return factory.CreateClient();
    }

    [Fact]
    public async Task Get_WithoutSecret_IsUnauthorized()
    {
        var client = Client(out var factory);
        using var _ = factory;
        var resp = await client.GetAsync("/api/internal/kitting?skuCode=MC-FRXX-LM-054-A&quantity=500");
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_WithSecret_ReturnsKittingResult()
    {
        var client = Client(out var factory);
        using var _ = factory;
        using var req = new HttpRequestMessage(HttpMethod.Get,
            "/api/internal/kitting?skuCode=MC-FRXX-LM-054-A&quantity=500");
        req.Headers.TryAddWithoutValidation("X-Internal-Secret", InternalApiSecret.DevelopmentDefault);
        using var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var json = await resp.Content.ReadFromJsonAsync<Envelope>();
        json!.code.Should().Be(200);
        json.data.Should().NotBeNull();
        json.data!.skuCode.Should().Be("MC-FRXX-LM-054-A");
        json.data.totalLines.Should().Be(3);
        json.data.complete.Should().BeTrue(); // 采购量播种后 500 只齐套
        json.data.rate.Should().Be(1m);
    }

    private sealed class Envelope
    {
        public int code { get; set; }
        public Data? data { get; set; }
        public sealed class Data
        {
            public string skuCode { get; set; } = "";
            public int totalLines { get; set; }
            public bool complete { get; set; }
            public decimal rate { get; set; }
        }
    }
}
