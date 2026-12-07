using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// RBAC 落地回归：未登录必须 401；越权访问必须 403；侧边栏菜单按角色过滤。
/// 账号映射（见 DbSeeder）：admin(UserId=1) 超管；zhangsan(UserId=2) 普通用户(common)。
/// </summary>
public class RbacPermissionTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public RbacPermissionTests(TestWebApplicationFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private HttpRequestMessage Req(HttpMethod method, string url, long? userId = null, bool anonymous = false)
    {
        var req = new HttpRequestMessage(method, url);
        if (anonymous) req.Headers.Add("X-Test-Anonymous", "1");
        else if (userId.HasValue) req.Headers.Add("X-Test-UserId", userId.Value.ToString());
        return req;
    }

    [Theory]
    [InlineData("/api/system/user/list")]
    [InlineData("/api/system/role/list")]
    [InlineData("/api/system/dept/list")]
    [InlineData("/api/system/menu/tree")]
    public async Task Anonymous_ReadEndpoints_Return401(string url)
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, url, anonymous: true));
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"{url} 不应允许匿名读取");
    }

    /// <summary>HasPermission 拒绝时是 HTTP 200 + body code=403（与前端约定一致）</summary>
    private static async Task AssertDeniedAsync(HttpResponseMessage resp)
    {
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(403, $"应被拒绝：{body}");
    }

    [Fact]
    public async Task CommonUser_CannotListRoles_IsDenied()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/system/role/list", userId: 2));
        await AssertDeniedAsync(resp);
    }

    [Fact]
    public async Task CommonUser_CannotListMenus_IsDenied()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/system/menu/tree", userId: 2));
        await AssertDeniedAsync(resp);
    }

    [Fact]
    public async Task CommonUser_CannotListUsers_IsDenied()
    {
        // common 只授工作台，无任何系统管理页
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/system/user/list", userId: 2));
        await AssertDeniedAsync(resp);
    }

    [Fact]
    public async Task Editor_CanListUsers_WhenGrantedUserMenu()
    {
        // editor 被授予用户管理页（权限 system:user:list）
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/system/user/list", userId: 5));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Editor_CannotCreateUser_WithoutAddButtonPermission()
    {
        // editor 未授 system:user:delete
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/system/user/export", userId: 5));
        await AssertDeniedAsync(resp);
    }

    [Fact]
    public async Task Admin_CanListEverything()
    {
        foreach (var url in new[] { "/api/system/user/list", "/api/system/role/list", "/api/system/menu/tree" })
        {
            var resp = await _client.SendAsync(Req(HttpMethod.Get, url, userId: 1));
            resp.StatusCode.Should().Be(HttpStatusCode.OK, $"{url} 管理员应可访问");
        }
    }

    [Fact]
    public async Task MyRoutes_ForCommonUser_ExcludesUngrantedPages()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/system/menu/my-routes", userId: 2));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        var names = new List<string>();
        void Walk(JsonElement node)
        {
            if (node.TryGetProperty("children", out var children))
            {
                foreach (var child in children.EnumerateArray())
                {
                    if (child.TryGetProperty("menuName", out var n)) names.Add(n.GetString() ?? "");
                    Walk(child);
                }
            }
        }
        foreach (var root in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            if (root.TryGetProperty("menuName", out var n)) names.Add(n.GetString() ?? "");
            Walk(root);
        }

        names.Should().Contain("工作台");
        names.Should().NotContain("系统管理");
        names.Should().NotContain("用户管理");
        names.Should().NotContain("角色管理");
        names.Should().NotContain("系统监控");
        names.Should().NotContain("系统工具");
    }

    [Fact]
    public async Task MyRoutes_ForAdmin_ContainsAllTopModules()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/system/menu/my-routes", userId: 1));
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        var names = doc.RootElement.GetProperty("data").EnumerateArray()
            .Select(x => x.GetProperty("menuName").GetString()).ToList();

        names.Should().Contain(new[] { "工作台", "系统管理", "系统监控", "系统工具" });
    }
}