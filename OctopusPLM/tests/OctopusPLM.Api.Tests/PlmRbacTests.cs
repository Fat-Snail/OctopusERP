using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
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
    private readonly PlmTestFactory _factory;

    public PlmRbacTests(PlmTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static HttpRequestMessage Req(
        HttpMethod method, string url, string? role = null, string? userId = null, bool oidcRoleClaim = false)
    {
        var req = new HttpRequestMessage(method, url);
        if (userId != null) req.Headers.Add("X-Test-UserId", userId);
        if (role != null) req.Headers.Add("X-Test-Role", role);
        if (oidcRoleClaim) req.Headers.Add("X-Test-Role-Claim-Only", "1");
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
    public async Task YiYouAdmin_CanReadVectorModelStatus()
    {
        // 集团管理员功能权限齐全，与超管等价；否则演示账号会一直查询失败
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/vector/model/status", role: "yiyi_admin", userId: "510"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RealOidcRoleClaim_Admin_CanReadVectorModelStatus()
    {
        // 真实 OIDC token 只带 "role" claim（无 ClaimTypes.Role），RequireRole 必须仍能识别。
        // 此前测试工厂一律塞 ClaimTypes.Role，掩盖了「真实登录全部 403」的错位。
        var resp = await _client.SendAsync(Req(
            HttpMethod.Get, "/api/vector/model/status", role: "admin", userId: "1", oidcRoleClaim: true));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RealOidcRoleClaim_YiYouAdmin_CanReadVectorModelStatus()
    {
        var resp = await _client.SendAsync(Req(
            HttpMethod.Get, "/api/vector/model/status", role: "yiyi_admin", userId: "510", oidcRoleClaim: true));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RealOidcRoleClaim_Editor_IsStillForbidden()
    {
        var resp = await _client.SendAsync(Req(
            HttpMethod.Get, "/api/vector/model/status", role: "editor", userId: "2", oidcRoleClaim: true));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public void RoleClaimNormalizer_MapsOidcRoleToClaimTypesRole()
    {
        var identity = new ClaimsIdentity(
            [new Claim("role", "admin"), new Claim("sub", "1")], "Bearer", nameType: "name", roleType: ClaimTypes.Role);
        var principal = new ClaimsPrincipal(identity);

        principal.IsInRole("admin").Should().BeFalse("归一化前 RequireRole 应读不到");

        OctopusCommon.Security.RoleClaimNormalizer.Normalize(principal);

        principal.IsInRole("admin").Should().BeTrue("归一化后 RequireRole 应能识别");
        principal.FindAll("role").Should().ContainSingle();
    }

    [Fact]
    public async Task CommonUser_CanStillReadProducts()
    {
        // 反向保障：收紧写操作不该把日常查看一起锁死
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/product/list?page=1&size=5", role: "common", userId: "2"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── my-perms 与策略表同源 ────────────────────────────────
    //
    // PLM 的写权限由命名策略把关，前端需要一份「我能干什么」的清单。
    // 下面几个用例锁住一个性质：**策略表和 my-perms 不可能漂移**——
    // 任何一方单独被改（加了策略忘了发权限码，或反之），这里就会红。

    private async Task<List<string>> MyPermsAsync(string? role, string? userId)
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/plm/my-perms", role: role, userId: userId));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("code").GetInt32().Should().Be(200);
        return json.GetProperty("data").EnumerateArray().Select(x => x.GetString()!).ToList();
    }

    [Fact]
    public async Task MyPerms_Admin_HasWildcard()
    {
        var perms = await MyPermsAsync(role: "admin", userId: "1");
        perms.Should().Contain("*", "admin 全量：与 UMC 的通配语义对齐");
    }

    [Fact]
    public async Task MyPerms_Editor_MatchesPolicyRulesExactly()
    {
        var expected = OctopusPLM.Api.Services.PlmPolicies.Rules
            .Where(r => r.Roles.Contains("editor"))
            .Select(r => r.Capability)
            .ToList();

        var perms = await MyPermsAsync(role: "editor", userId: "2");
        // 不多不少：editor 的清单必须正好是策略表里允许 editor 的那些码
        perms.Should().BeEquivalentTo(expected);
        perms.Should().NotContain(OctopusPLM.Api.Services.PlmPermissions.VectorAdmin,
            "模型运维只给 admin");
    }

    [Fact]
    public async Task MyPerms_Common_IsEmpty()
    {
        var perms = await MyPermsAsync(role: "common", userId: "2");
        perms.Should().BeEmpty("普通员工在 PLM 没有任何写权限");
    }

    [Fact]
    public async Task RegisteredPolicies_AreBuiltFromRulesTable()
    {
        // Program.cs 必须按 Rules 表注册策略；漏注册一条 = 该策略不存在 = 控制器报错或裸奔
        using var scope = _factory.Services.CreateScope();
        var provider = scope.ServiceProvider
            .GetRequiredService<Microsoft.AspNetCore.Authorization.IAuthorizationPolicyProvider>();

        foreach (var rule in OctopusPLM.Api.Services.PlmPolicies.Rules)
        {
            var policy = await provider.GetPolicyAsync(rule.Policy);
            policy.Should().NotBeNull($"策略 {rule.Policy} 应由 Rules 表派生注册");

            var allowed = policy!.Requirements
                .OfType<Microsoft.AspNetCore.Authorization.Infrastructure.RolesAuthorizationRequirement>()
                .SelectMany(r => r.AllowedRoles)
                .ToList();
            allowed.Should().BeEquivalentTo(rule.Roles,
                $"{rule.Policy} 的允许角色应与权限码 {rule.Capability} 同源");
        }
    }
}
