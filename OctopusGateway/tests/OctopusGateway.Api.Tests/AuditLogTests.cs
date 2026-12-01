using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace OctopusGateway.Api.Tests;

/// <summary>FR-12：网关统一审计日志落库与跨系统查询验收。</summary>
public class AuditLogTests : IClassFixture<GatewayTestFactory>
{
    private readonly GatewayTestFactory _factory;
    private static readonly JsonSerializerOptions _json = GatewayTestJson.Options;

    public AuditLogTests(GatewayTestFactory factory) => _factory = factory;

    private HttpClient AuthClient(string user = "audit-user")
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add("X-Test-UserId", user);
        return client;
    }

    [Fact]
    public async Task AuditQuery_WithoutToken_Returns401()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var resp = await client.GetAsync("/octopus/audit");
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ForwardedRequest_WritesAuditEvent_WithMaskedParams()
    {
        var client = AuthClient("audit-write-user");
        var resp = await client.GetAsync("/gw/crm/api/echo?keyword=abc&password=secret123&token=xyz");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var q = await AuthClient("audit-write-user").GetAsync("/octopus/audit?system=crm&userId=audit-write-user");
        var doc = await q.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(1);

        var row = data.GetProperty("rows").EnumerateArray().First(r =>
            r.GetProperty("path").GetString() == "/gw/crm/api/echo");
        row.GetProperty("system").GetString().Should().Be("crm");
        row.GetProperty("userId").GetString().Should().Be("audit-write-user");
        row.GetProperty("operation").GetString().Should().Be("read");
        row.GetProperty("method").GetString().Should().Be("GET");
        row.GetProperty("status").GetInt32().Should().Be(1);
        var param = row.GetProperty("params").GetString()!;
        param.Should().Contain("keyword=abc");
        param.Should().Contain("password=***");
        param.Should().Contain("token=***");
        param.Should().NotContain("secret123");
        param.Should().NotContain("xyz");
    }

    [Fact]
    public async Task AuditQuery_FiltersBySystemAndStatus()
    {
        var write = AuthClient("audit-filter-user");
        await write.GetAsync("/gw/oa/api/echo"); // 200 → status=1
        await write.GetAsync("/gw/unknown-system/api/echo"); // 404 → 仍写审计 status=0

        var q = await AuthClient("audit-filter-user").GetAsync("/octopus/audit?userId=audit-filter-user&status=0");
        var doc = await q.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var data = doc!.RootElement.GetProperty("data");
        var rows = data.GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(r => r.GetProperty("status").GetInt32() == 0);
        rows.Should().Contain(r => r.GetProperty("system").GetString() == "unknown-system");
    }

    [Fact]
    public async Task AuditQuery_SupportsPagination()
    {
        var write = AuthClient("audit-page-user");
        for (var i = 0; i < 3; i++)
            await write.GetAsync($"/gw/plm/api/echo?i={i}");

        var q = await AuthClient("audit-page-user").GetAsync(
            "/octopus/audit?system=plm&userId=audit-page-user&pageNum=1&pageSize=2");
        var doc = await q.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var data = doc!.RootElement.GetProperty("data");
        data.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(3);
        data.GetProperty("rows").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public async Task SelfEndpoints_AreNotAudited()
    {
        var client = AuthClient("audit-self-user");
        await client.GetAsync("/health");
        await client.GetAsync("/octopus/diagnostics");

        var q = await AuthClient("audit-self-user").GetAsync("/octopus/audit?userId=audit-self-user");
        var doc = await q.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("data").GetProperty("total").GetInt32().Should().Be(0);
    }
}
