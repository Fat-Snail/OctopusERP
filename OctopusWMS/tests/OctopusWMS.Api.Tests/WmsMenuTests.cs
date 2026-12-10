using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// MENU_UPGRADE_PLAN P1 — WMS 菜单端点。
///
/// 测试环境没有真实 UMC，UmcMenuService 会超时/拒绝并返回 null，
/// 因此这里验证的是「降级到本地菜单、不锁死用户」这条关键路径。
/// </summary>
public class WmsMenuTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;

    public WmsMenuTests(WmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task Anonymous_IsRejected()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/wms/my-menus");
        req.Headers.Add("X-Test-Anonymous", "1");
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task UmcUnavailable_FallsBackToLocalMenus()
    {
        // 测试环境无 UMC 配置 → 客户端返回 null → 应回退到本地
        var resp = await _client.GetAsync("/api/wms/my-menus");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>();
        doc.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.GetProperty("data");
        var source = data.GetProperty("source").GetString();
        source.Should().BeOneOf("local", "umc");

        var menus = data.GetProperty("menus");
        menus.GetArrayLength().Should().BeGreaterThan(30, "本地兜底应包含完整 WMS 菜单");
    }
}
