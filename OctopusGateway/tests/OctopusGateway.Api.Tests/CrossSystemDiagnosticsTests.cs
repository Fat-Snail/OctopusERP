using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace OctopusGateway.Api.Tests;

/// <summary>网关诊断端点聚合各下游跨系统链路状态：可达则汇总、不可达则降级、绝不泄露密钥。</summary>
public class CrossSystemDiagnosticsTests : IClassFixture<GatewayTestFactory>
{
    private readonly GatewayTestFactory _factory;

    public CrossSystemDiagnosticsTests(GatewayTestFactory factory) => _factory = factory;

    [Fact]
    public async Task Diagnostics_AggregatesCrossSystemLinks_FromStub()
    {
        var overrides = new Dictionary<string, string?> { ["CrossSystemDiagnostics:TimeoutMs"] = "800" };
        foreach (var system in GatewayTestFactory.AllSystems)
            overrides[$"ReverseProxy:Clusters:{system}:Destinations:d1:Address"] = _factory.StubUrl + "/";
        var client = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(overrides))).CreateClient();

        var resp = await client.GetAsync("/octopus/diagnostics");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await resp.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(body);
        var cross = doc.RootElement.GetProperty("data").GetProperty("crossSystem");

        cross.GetProperty("total").GetInt32().Should().Be(GatewayTestFactory.AllSystems.Length);
        cross.GetProperty("reachable").GetInt32().Should().Be(GatewayTestFactory.AllSystems.Length);
        cross.GetProperty("configuredLinks").GetInt32().Should().Be(GatewayTestFactory.AllSystems.Length);
        cross.GetProperty("missingLinks").GetInt32().Should().Be(GatewayTestFactory.AllSystems.Length);

        var plm = cross.GetProperty("systems").EnumerateArray().First(x => x.GetProperty("system").GetString() == "plm");
        plm.GetProperty("status").GetString().Should().Be("ok");
        var links = plm.GetProperty("links").EnumerateArray().ToList();
        links.Should().HaveCount(2);
        links[0].GetProperty("source").GetString().Should().Be("STUB");
        links[0].GetProperty("configured").GetBoolean().Should().BeTrue();

        // 不回传 configKey / 密钥值 / 错误详情
        body.Should().NotContain("Webhooks:PlmBaseUrl");
        body.Should().NotContain("SharedSecret");
    }

    [Fact]
    public async Task Diagnostics_WithUnreachableDownstream_StillReturnsSnapshot()
    {
        var client = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CrossSystemDiagnostics:TimeoutMs"] = "200",
                ["ReverseProxy:Clusters:wms:Destinations:d1:Address"] = "http://127.0.0.1:1/",
                ["ReverseProxy:Clusters:plm:Destinations:d1:Address"] = _factory.StubUrl + "/",
            }))).CreateClient();

        var resp = await client.GetAsync("/octopus/diagnostics");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(GatewayTestJson.Options);
        var cross = doc!.RootElement.GetProperty("data").GetProperty("crossSystem");
        cross.GetProperty("unreachable").GetInt32().Should().BeGreaterThan(0);

        var wms = cross.GetProperty("systems").EnumerateArray().First(x => x.GetProperty("system").GetString() == "wms");
        wms.GetProperty("status").GetString().Should().Be("unreachable");
        wms.GetProperty("links").GetArrayLength().Should().Be(0);

        var plm = cross.GetProperty("systems").EnumerateArray().First(x => x.GetProperty("system").GetString() == "plm");
        plm.GetProperty("status").GetString().Should().Be("ok");
    }
}
