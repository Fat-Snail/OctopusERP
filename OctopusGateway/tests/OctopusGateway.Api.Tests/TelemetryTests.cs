using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace OctopusGateway.Api.Tests;

/// <summary>FR-13：OpenTelemetry 链路贯穿与诊断快照验收。</summary>
public class TelemetryTests : IClassFixture<GatewayTestFactory>
{
    private readonly GatewayTestFactory _factory;
    private static readonly JsonSerializerOptions _json = GatewayTestJson.Options;

    public TelemetryTests(GatewayTestFactory factory) => _factory = factory;

    [Fact]
    public async Task Diagnostics_ExposesTelemetryStatus()
    {
        var resp = await _factory.CreateClient().GetAsync("/octopus/diagnostics");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("data").GetProperty("telemetry").GetProperty("serviceName")
            .GetString().Should().Be("octopus-gateway");
        var telemetry = doc.RootElement.GetProperty("data").GetProperty("telemetry");
        telemetry.GetProperty("tracesEnabled").GetBoolean().Should().BeTrue();
        telemetry.GetProperty("metricsEnabled").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Forward_PropagatesTraceparentToDownstream()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add("X-Test-UserId", "trace-user");
        // 标准 W3C traceparent：version-traceid-spanid-flags
        const string traceparent = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";
        client.DefaultRequestHeaders.Add("traceparent", traceparent);

        var resp = await client.GetAsync("/gw/crm/api/echo");
        resp.EnsureSuccessStatusCode();
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("data").GetProperty("traceparent").GetString()
            .Should().Contain("4bf92f3577b34da6a3ce929d0e0e4736");
    }

    [Fact]
    public async Task Forward_AuditEventCarriesTraceId()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add("X-Test-UserId", "trace-audit-user");
        const string traceparent = "00-11112222333344445555666677778888-00f067aa0ba902b7-01";
        client.DefaultRequestHeaders.Add("traceparent", traceparent);
        await client.GetAsync("/gw/oa/api/echo");

        var q = await client.GetAsync("/octopus/audit?userId=trace-audit-user");
        var doc = await q.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var row = doc!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().First();
        row.GetProperty("traceId").GetString().Should().Be("11112222333344445555666677778888");
    }
}
