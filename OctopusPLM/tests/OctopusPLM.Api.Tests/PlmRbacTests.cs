using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusPLM.Api.Tests;

/// <summary>
/// PLM RBAC 回归：主数据/配置类写操作只允许 admin|editor，模型运维只允许 admin。
/// 加固前这些端点只有类级 [Authorize]，任何登录用户（含 common）都能改商品、
/// 删类目、改渠道映射，甚至触发 CLIP 模型下载。
/// </summary>
public class PlmRbacTests : IClassFixture<PlmTestFactory>
{
    private readonly HttpClient _client;

    public PlmRbacTests(PlmTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static HttpRequestMessage Req(HttpMethod method, string url, string? role = null, string? userId = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (userId != null) req.Headers.Add("X-Test-UserId", userId);
        if (role != null) req.Headers.Add("X-Test-Role", role);
        return req;
    }

    private static HttpRequestMessage Json(HttpMethod method, string url, object body, string? role = null, string? userId = null)
    {
        var req = Req(method, url, role, userId);
        req.Content = JsonContent.Create(body);
        return req;
    }

    private static readonly object ProductPayload = new
    {
        categoryId = 5L,
        productName = "RBAC 测试手机",
        description = "权限用例",
        attributes = new Dictionary<string, string>(),
        skus = new[] { new { skuCode = "RBAC-PHONE-1", price = 1999m, stock = 5, saleAttributes = new Dictionary<string, string>() } },
    };

    [Fact]
    public async Task CommonUser_CannotCreateProduct()
    {
        var resp = await _client.SendAsync(Json(HttpMethod.Post, "/api/product", ProductPayload, role: "common", userId: "2"));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Editor_CanCreateProduct()
    {
        var resp = await _client.SendAsync(Json(HttpMethod.Post, "/api/product", ProductPayload, role: "editor", userId: "2"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
    }

    [Fact]
    public async Task Anonymous_StillRejected()
    {
        var resp = await _client.SendAsync(Json(HttpMethod.Post, "/api/product", ProductPayload));
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CommonUser_CannotCreateCategory()
    {
        var resp = await _client.SendAsync(Json(
            HttpMethod.Post, "/api/category", new { categoryName = "RBAC 类目", parentId = 0L, orderNum = 1 },
            role: "common", userId: "2"));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CommonUser_CannotManageChannelMappings()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Delete, "/api/channel/1", role: "common", userId: "2"));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CommonUser_CannotPublishProduct()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/product/1/publish", role: "common", userId: "2"));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Editor_CannotTouchVectorModelAdmin()
    {
        // 模型下载属于运维动作：editor 也不行，只给 admin
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/vector/model/status", role: "editor", userId: "2"));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Admin_CanReadVectorModelStatus()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/vector/model/status", role: "admin", userId: "1"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CommonUser_CanStillReadProducts()
    {
        // 反向保障：收紧写操作不该把日常查看一起锁死
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/product/list?page=1&size=5", role: "common", userId: "2"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
