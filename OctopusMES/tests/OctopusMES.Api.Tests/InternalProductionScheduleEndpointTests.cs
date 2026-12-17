using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using OctopusCommon.Security;

namespace OctopusMES.Api.Tests;

/// <summary>YE-28 排产内部接口：X-Internal-Secret 鉴权 + 按 SKU 返回排产时间轴。</summary>
public class InternalProductionScheduleEndpointTests
{
    private static HttpClient Client(out MesTestFactory factory)
    {
        factory = new MesTestFactory();
        return factory.CreateClient();
    }

    [Fact]
    public async Task Get_WithoutSecret_IsUnauthorized()
    {
        var client = Client(out var factory);
        using var _ = factory;
        var resp = await client.GetAsync("/api/internal/production-schedule?skuCode=MC-FRXX-LM-054-A");
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_WithSecret_ReturnsSchedule()
    {
        var client = Client(out var factory);
        using var _ = factory;
        using var req = new HttpRequestMessage(HttpMethod.Get,
            "/api/internal/production-schedule?skuCode=MC-FRXX-LM-054-A");
        req.Headers.TryAddWithoutValidation("X-Internal-Secret", InternalApiSecret.DevelopmentDefault);
        using var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var json = await resp.Content.ReadFromJsonAsync<Envelope>();
        json!.code.Should().Be(200);
        json.data.Should().NotBeNull();
        json.data!.skuCode.Should().Be("MC-FRXX-LM-054-A");
        json.data.hasSchedule.Should().BeTrue();
        json.data.workOrderCount.Should().BeGreaterThan(0);
        json.data.earliestStart.Should().NotBeNull();
        json.data.latestEnd.Should().NotBeNull();
    }

    private sealed class Envelope
    {
        public int code { get; set; }
        public Data? data { get; set; }
        public sealed class Data
        {
            public string skuCode { get; set; } = "";
            public bool hasSchedule { get; set; }
            public int workOrderCount { get; set; }
            public DateTime? earliestStart { get; set; }
            public DateTime? latestEnd { get; set; }
        }
    }
}
