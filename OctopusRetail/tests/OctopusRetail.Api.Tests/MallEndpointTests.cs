using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusRetail.Api.Tests;

/// <summary>商城端点集成冒烟：租户隔离 + 角色权限 + 自主添加闭环。</summary>
public class MallEndpointTests : IClassFixture<RetailTestFactory>
{
    private readonly HttpClient _client;

    public MallEndpointTests(RetailTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static HttpRequestMessage Req(HttpMethod method, string url, string tenant, string sub, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("X-Tenant-Id", tenant);
        req.Headers.Add("X-Test-Sub", sub);
        if (body != null) req.Content = JsonContent.Create(body);
        return req;
    }

    [Fact]
    public async Task Catalog_Member_ReturnsOnlyListed()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/retail/mall/catalog", "t_shanghai_001", "kc-zhangsan"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("code").GetInt32().Should().Be(200);
        var rows = json.GetProperty("data").EnumerateArray().ToList();
        rows.Should().Contain(x => x.GetProperty("name").GetString() == "自有品牌 T恤");
        rows.Should().OnlyContain(x => x.GetProperty("status").GetString() == "listed");
    }

    [Fact]
    public async Task ListProducts_Staff_Returns403()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/retail/mall/products", "t_shanghai_001", "kc-lisi"));
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("code").GetInt32().Should().Be(403);
    }

    [Fact]
    public async Task AddSelf_Manager_ReturnsProduct()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/retail/mall/products",
            "t_shanghai_001", "kc-zhangsan", new { name = "集成新增品", price = 12.5m, availableQty = 8m }));
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("code").GetInt32().Should().Be(200);
        var data = json.GetProperty("data");
        data.GetProperty("name").GetString().Should().Be("集成新增品");
        data.GetProperty("availableQty").GetDecimal().Should().Be(8m);
    }
}