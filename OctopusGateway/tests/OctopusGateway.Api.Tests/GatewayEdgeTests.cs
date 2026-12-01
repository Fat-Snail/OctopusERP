using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace OctopusGateway.Api.Tests;

/// <summary>FR-15：网关边界补强（匿名豁免端点、CORS 白名单、未知路由、转发头）。</summary>
public class GatewayEdgeTests : IClassFixture<GatewayTestFactory>
{
    private readonly GatewayTestFactory _factory;
    private static readonly JsonSerializerOptions _json = GatewayTestJson.Options;

    public GatewayEdgeTests(GatewayTestFactory factory) => _factory = factory;

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/full")]
    [InlineData("/octopus/diagnostics")]
    [InlineData("/_self/echo")]
    public async Task SelfEndpoints_Anonymous_Returns200(string path)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var resp = await client.GetAsync(path);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
    }

    [Theory]
    [InlineData("http://localhost:5184")]
    [InlineData("http://localhost:5185")]
    public async Task CorsPreflight_AllowedOrigin_ReturnsAllowHeader(string origin)
    {
        var client = _factory.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Options, "/gw/crm/api/echo");
        req.Headers.Add("Origin", origin);
        req.Headers.Add("Access-Control-Request-Method", "GET");
        var resp = await client.SendAsync(req);
        resp.Headers.TryGetValues("Access-Control-Allow-Origin", out var values).Should().BeTrue();
        values!.Should().Contain(origin);
    }

    [Fact]
    public async Task CorsPreflight_DisallowedOrigin_NoAllowHeader()
    {
        var client = _factory.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Options, "/gw/crm/api/echo");
        req.Headers.Add("Origin", "http://evil.example.com");
        req.Headers.Add("Access-Control-Request-Method", "GET");
        var resp = await client.SendAsync(req);
        resp.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public async Task UnknownGatewayRoute_WithAuth_Returns404()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add("X-Test-UserId", "unknown-route-user");
        var resp = await client.GetAsync("/gw/unknown-system/api/echo");
        resp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Forward_PreservesQueryString()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        client.DefaultRequestHeaders.Add("X-Test-UserId", "query-user");
        var resp = await client.GetAsync("/gw/self/api/echo?foo=bar&page=2");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        // 前缀被剥离，但查询串必须原样透传给下游
        doc!.RootElement.GetProperty("data").GetProperty("path").GetString().Should().Be("/api/echo");
        doc.RootElement.GetProperty("data").GetProperty("query").GetString().Should().Be("?foo=bar&page=2");
    }
}
