using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Net.Http;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// RBAC 加固回归：此前 RoleController 的 status/menu/dept、UserController 的 authRole，
/// 以及 Dict/Menu/Post 的写端点没有任何权限校验，任何登录用户都能越权授权/提权。
/// 本测试锁定这些端点必须鉴权，且内置 admin 角色不可删、不可改标识、不可禁用。
///
/// 账号映射（见 DbSeeder）：
///   admin(UserId=1, admin)；zhangsan(UserId=2, common)；editor(UserId=5, editor)。
/// editor 已授 system:user:edit（按钮 1003）与用户管理页，但未授任何 role/menu/dict/post 的写权限。
/// </summary>
public class RbacHardeningTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public RbacHardeningTests(TestWebApplicationFactory factory)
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

    private static async Task<JsonElement> ReadBodyAsync(HttpResponseMessage resp)
    {
        var body = await resp.Content.ReadAsStringAsync();
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    /// <summary>HasPermission 拒绝时是 HTTP 200 + body code=403。</summary>
    private static async Task AssertDeniedAsync(HttpResponseMessage resp)
    {
        var root = await ReadBodyAsync(resp);
        root.GetProperty("code").GetInt32().Should().Be(403);
    }

    /// <summary>业务失败：HTTP 200 + code != 200，且消息包含指定关键字。</summary>
    private static async Task AssertBusinessRejectedAsync(HttpResponseMessage resp, string keyword)
    {
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var root = await ReadBodyAsync(resp);
        root.GetProperty("code").GetInt32().Should().NotBe(200);
        var msg = root.GetProperty("msg").GetString() ?? "";
        msg.Should().Contain(keyword);
    }

    // ── 匿名调用写端点一律 401 ─────────────────────────────

    [Theory]
    [InlineData("POST", "/api/system/role/menu")]
    [InlineData("POST", "/api/system/role/dept")]
    [InlineData("PUT", "/api/system/role/status")]
    [InlineData("PUT", "/api/system/user/authRole?userId=2&roleIds=1")]
    [InlineData("POST", "/api/system/dict/type")]
    [InlineData("POST", "/api/system/menu")]
    [InlineData("POST", "/api/system/post")]
    public async Task Anonymous_WriteEndpoints_Return401(string method, string url)
    {
        var req = Req(new HttpMethod(method), url, anonymous: true);
        req.Content = JsonContent.Create(new { });
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"{url} 不应允许匿名写入");
    }

    // ── 越权：普通用户/editor 不能调角色授权端点 ───────────

    [Theory]
    [InlineData(2)] // common
    [InlineData(5)] // editor（有 user:edit，但无 role:edit）
    public async Task NonAdmin_CannotBindRoleMenu(long userId)
    {
        var req = Req(HttpMethod.Post, "/api/system/role/menu", userId);
        req.Content = JsonContent.Create(new { roleId = 3, menuIds = new long[] { 1, 2, 3 } });
        await AssertDeniedAsync(await _client.SendAsync(req));
    }

    [Fact]
    public async Task NonAdmin_CannotBindRoleDept()
    {
        var req = Req(HttpMethod.Post, "/api/system/role/dept", userId: 2);
        req.Content = JsonContent.Create(new { roleId = 3, dataScope = "1", deptIds = new long[] { } });
        await AssertDeniedAsync(await _client.SendAsync(req));
    }

    [Fact]
    public async Task NonAdmin_CannotUpdateRoleStatus()
    {
        var req = Req(HttpMethod.Put, "/api/system/role/status", userId: 2);
        req.Content = JsonContent.Create(new { userId = 3, status = 0 });
        await AssertDeniedAsync(await _client.SendAsync(req));
    }

    // ── 提权：不能通过 authRole 给自己/他人授予 admin 角色 ─

    [Fact]
    public async Task Editor_CannotGrantAdminRole_ToAnyone()
    {
        // editor 有 system:user:edit，可以通过鉴权；但不允许授予 admin 角色
        var req = Req(HttpMethod.Put, "/api/system/user/authRole?userId=5&roleIds=1", userId: 5);
        req.Content = JsonContent.Create(new { });
        await AssertBusinessRejectedAsync(await _client.SendAsync(req), "超级管理员");
    }

    [Fact]
    public async Task CommonUser_CannotBindRoles_AtAll()
    {
        // common 连 system:user:edit 都没有，先被 HasPermission 挡住
        var req = Req(HttpMethod.Put, "/api/system/user/authRole?userId=2&roleIds=1", userId: 2);
        req.Content = JsonContent.Create(new { });
        await AssertDeniedAsync(await _client.SendAsync(req));
    }

    [Fact]
    public async Task Admin_BindRoles_RejectsMalformedRoleIds()
    {
        var req = Req(HttpMethod.Put, "/api/system/user/authRole?userId=2&roleIds=not-a-number", userId: 1);
        req.Content = JsonContent.Create(new { });
        await AssertBusinessRejectedAsync(await _client.SendAsync(req), "角色ID格式");
    }

    [Fact]
    public async Task Admin_BindRoles_RejectsNonExistingRole()
    {
        var req = Req(HttpMethod.Put, "/api/system/user/authRole?userId=2&roleIds=999999", userId: 1);
        req.Content = JsonContent.Create(new { });
        await AssertBusinessRejectedAsync(await _client.SendAsync(req), "角色不存在");
    }

    // ── 内置 admin 角色保护 ────────────────────────────────

    [Fact]
    public async Task Admin_CannotDeleteBuiltinAdminRole()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Delete, "/api/system/role/1", userId: 1));
        await AssertBusinessRejectedAsync(resp, "不允许删除");
    }

    [Fact]
    public async Task Admin_CannotDisableBuiltinAdminRole()
    {
        var req = Req(HttpMethod.Put, "/api/system/role/status", userId: 1);
        req.Content = JsonContent.Create(new { userId = 1, status = 0 });
        await AssertBusinessRejectedAsync(await _client.SendAsync(req), "不允许禁用");
    }

    [Fact]
    public async Task Admin_CannotRenameBuiltinAdminRoleKey()
    {
        var req = Req(HttpMethod.Put, "/api/system/role", userId: 1);
        req.Content = JsonContent.Create(new
        {
            roleId = 1,
            roleName = "超级管理员",
            roleKey = "admin_renamed",
            roleSort = 1,
            dataScope = "1",
            status = 1,
            menuIds = Array.Empty<long>(),
            remark = (string?)null
        });
        await AssertBusinessRejectedAsync(await _client.SendAsync(req), "不允许修改");
    }

    [Fact]
    public async Task Admin_CannotCreateAnotherAdminRoleKey()
    {
        var req = Req(HttpMethod.Post, "/api/system/role", userId: 1);
        req.Content = JsonContent.Create(new
        {
            roleName = "伪超管",
            roleKey = "admin",
            roleSort = 99,
            dataScope = "1",
            status = 1,
            menuIds = Array.Empty<long>(),
            remark = (string?)null
        });
        await AssertBusinessRejectedAsync(await _client.SendAsync(req), "不允许创建");
    }

    // ── Dict/Menu/Post 写端点必须鉴权 ──────────────────────

    [Theory]
    [InlineData("POST", "/api/system/dict/type")]
    [InlineData("PUT", "/api/system/dict/type")]
    [InlineData("DELETE", "/api/system/dict/type/1")]
    [InlineData("POST", "/api/system/dict/data")]
    [InlineData("PUT", "/api/system/dict/data")]
    [InlineData("DELETE", "/api/system/dict/data/1")]
    [InlineData("POST", "/api/system/menu")]
    [InlineData("PUT", "/api/system/menu")]
    [InlineData("DELETE", "/api/system/menu/999")]
    [InlineData("POST", "/api/system/post")]
    [InlineData("PUT", "/api/system/post")]
    [InlineData("DELETE", "/api/system/post/999")]
    public async Task CommonUser_CannotWriteDictMenuPost(string method, string url)
    {
        var req = Req(new HttpMethod(method), url, userId: 2);
        req.Content = JsonContent.Create(new { });
        await AssertDeniedAsync(await _client.SendAsync(req));
    }

    // ── 权限口径一致性：Me() 必须同时返回 C 页面级与 F 按钮级权限 ──

    [Fact]
    public async Task Me_ReturnsPageLevelPermission_ForEditor()
    {
        // editor 被授予用户管理页（C 菜单 100，Permission=system:user:list），
        // 但未单独授予 F 按钮 1001。旧版 Me() 只取 F 会漏掉此权限，导致刷新后权限丢失。
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/account/me", userId: 5));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var root = await ReadBodyAsync(resp);
        var perms = root.GetProperty("data").GetProperty("permissions")
            .EnumerateArray().Select(x => x.GetString()).ToList();
        perms.Should().Contain("system:user:list", "页面级权限必须包含在 Me 返回值中");
        perms.Should().Contain("system:user:add", "按钮级权限也必须包含");
    }
}
