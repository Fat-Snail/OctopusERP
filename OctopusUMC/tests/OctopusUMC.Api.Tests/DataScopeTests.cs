using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OctopusUMC.Api.Services;
using OctopusUMC.Infrastructure.Persistence;
using System.Security.Claims;
using System.Text.Json;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// 数据权限（Role.DataScope）回归。
/// 种子：admin(1) 全部；zhangsan(2) common=仅本人；lisi(3) common+editor → 本部门；
/// editor(5) editor → 本部门（行政部，仅自己）。
/// 矩阵见 Migrations/20261207_001_rbac_matrix.sql。
/// </summary>
public class DataScopeTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly TestWebApplicationFactory _factory;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public DataScopeTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<int> TotalUsers(long userId)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/system/user/list?pageNum=1&pageSize=100");
        req.Headers.Add("X-Test-UserId", userId.ToString());
        var resp = await _client.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200, body);
        return doc.RootElement.GetProperty("data").GetProperty("total").GetInt32();
    }

    [Fact]
    public async Task Admin_SeesAllUsers() => (await TotalUsers(1)).Should().BeGreaterThanOrEqualTo(6);

    [Fact]
    public async Task Editor_SeesOnlyOwnDeptMembers()
    {
        // editor(5)：editor 角色 DataScope=3（本部门=行政部），部门内只有他自己
        (await TotalUsers(5)).Should().Be(1);
    }

    [Fact]
    public async Task DeptScopeUser_SeesOwnDeptMembers()
    {
        // lisi(3)：common(4)+editor(3) 取最宽 → 技术部(3)，成员 zhangsan + lisi
        (await TotalUsers(3)).Should().Be(2);
    }

    [Fact]
    public async Task Editor_CannotReadOutOfScopeUserDetail()
    {
        // editor(5) 在行政部，读用户1(总裁办) 应被数据权限拒绝
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/system/user/1");
        req.Headers.Add("X-Test-UserId", "5");
        var resp = await _client.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(403);
    }

    [Fact]
    public async Task DeptTree_IsTrimmedByDataScope()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/system/dept/tree");
        req.Headers.Add("X-Test-UserId", "5"); // 行政部
        var resp = await _client.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);

        var names = new List<string>();
        void Walk(JsonElement e)
        {
            if (e.TryGetProperty("children", out var ch))
                foreach (var c in ch.EnumerateArray()) { names.Add(c.GetProperty("deptName").GetString()!); Walk(c); }
        }
        foreach (var root in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            names.Add(root.GetProperty("deptName").GetString()!);
            Walk(root);
        }

        names.Should().Contain("行政部");
        names.Should().Contain("章鱼科技有限公司"); // 祖先必须保留，否则树断链
        names.Should().NotContain("技术部");
        names.Should().NotContain("海星科技有限公司");
    }

    [Fact]
    public async Task Resolver_SelfScope_ForCommonRole()
    {
        using var scope = _factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<DataScopeService>();

        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "2"), // zhangsan: common
            new Claim(ClaimTypes.Role, "common"),
        }, "test"));

        var result = await svc.ResolveAsync(principal);
        result.OnlySelf.Should().BeTrue();
        result.All.Should().BeFalse();
        result.UserId.Should().Be(2);
    }

    [Fact]
    public async Task Resolver_WidestScopeWins_AndAdminIsAll()
    {
        using var scope = _factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<DataScopeService>();

        // lisi 同时 common(4) 与 editor(3) → 取最宽 = 3（本部门）
        var lisi = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "3"),
            new Claim(ClaimTypes.Role, "common"),
            new Claim(ClaimTypes.Role, "editor"),
        }, "test"));
        (await svc.ResolveAsync(lisi)).Scope.Should().Be(3);

        var admin = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "1"),
            new Claim(ClaimTypes.Role, "admin"),
        }, "test"));
        (await svc.ResolveAsync(admin)).All.Should().BeTrue();
    }

    [Fact]
    public async Task Editor_CannotReadOutOfScopeDeptDetail()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/system/dept/3");
        req.Headers.Add("X-Test-UserId", "5"); // editor：行政部，技术部(3) 在范围外
        var resp = await _client.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(403, body);
    }

    [Fact]
    public async Task Editor_ExcludeTree_IsTrimmedToOwnScope()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/system/dept/exclude/5");
        req.Headers.Add("X-Test-UserId", "5");
        var resp = await _client.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200, body);

        var names = new List<string>();
        void Walk(JsonElement e)
        {
            if (e.TryGetProperty("children", out var ch))
                foreach (var c in ch.EnumerateArray()) { names.Add(c.GetProperty("deptName").GetString()!); Walk(c); }
        }
        foreach (var root in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            names.Add(root.GetProperty("deptName").GetString()!);
            Walk(root);
        }

        names.Should().Contain("章鱼科技有限公司");
        names.Should().NotContain("技术部");
        names.Should().NotContain("行政部"); // 被排除节点本身
    }

    [Fact]
    public async Task Resolver_AccessChecks_AreScopeAware()
    {
        using var scope = _factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<DataScopeService>();
        var editor = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "5"),
            new Claim(ClaimTypes.Role, "editor"),
        }, "test"));

        (await svc.CanAccessDeptAsync(5, editor)).Should().BeTrue();
        (await svc.CanAccessDeptAsync(3, editor)).Should().BeFalse();
        (await svc.CanAccessDeptAsync(1, editor)).Should().BeFalse("祖先仅为展示保留，不可写");
        (await svc.CanAccessUserAsync(5, editor)).Should().BeTrue();
        (await svc.CanAccessUserAsync(1, editor)).Should().BeFalse();

        var ids = await svc.GetScopedUserIdsAsync(editor);
        ids.Should().NotBeNull();
        ids!.Should().Contain(5L);
        ids.Should().NotContain(1L);

        (await svc.CanAssignRolesAsync(new[] { 1L }, editor)).Should().BeFalse("admin 角色不可授予");
        (await svc.CanAssignRolesAsync(new[] { 3L }, editor)).Should().BeTrue();
    }
}