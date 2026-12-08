using FluentAssertions;
using OctopusWMS.Api.Services;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// WMS RBAC 落地回归。
///
/// 加固前 36 个控制器只有类级 [Authorize]：任何登录员工都能调整库存、建出库单、
/// 改仓库主数据、发起报关、配计费、改数据范围。本组测试锁住三件事：
/// 读端点对全员保留（不打断日常作业）、写端点按模块收紧、配置类仅 admin。
/// </summary>
public class WmsRbacTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public WmsRbacTests(WmsTestFactory factory) => _client = factory.CreateClient();

    private static HttpRequestMessage Req(HttpMethod m, string url, string? role = null,
        string? userId = null, bool anon = false, object? body = null)
    {
        var req = new HttpRequestMessage(m, url);
        if (anon) req.Headers.Add("X-Test-Anonymous", "1");
        if (userId is not null) req.Headers.Add("X-Test-UserId", userId);
        if (role is not null) req.Headers.Add("X-Test-Role", role);
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    private static async Task<int> CodeAsync(HttpResponseMessage resp)
    {
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("code").GetInt32();
    }

    // ── 匿名 ────────────────────────────────────────────

    [Fact]
    public async Task Anonymous_InventoryList_Is401()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/inventory", anon: true));
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ── 读端点对全员保留（刻意不收紧，避免打断日常查库）──────

    [Fact]
    public async Task CommonUser_CanReadInventory()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/inventory", role: "common"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await CodeAsync(resp)).Should().Be(200);
    }

    // ── 写端点：common 一律拒绝 ──────────────────────────

    [Theory]
    [InlineData("POST", "/api/warehouse")]
    [InlineData("POST", "/api/outbound")]
    [InlineData("POST", "/api/customs-products/validate")]
    [InlineData("POST", "/api/permissions/scopes")]
    public async Task CommonUser_Write_IsDenied(string method, string url)
    {
        var m = new HttpMethod(method);
        var resp = await _client.SendAsync(Req(m, url, role: "common", body: new { }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {url} 不应被普通员工调用");
    }

    // ── editor = 仓库作业岗：能动实物，不能动配置 ──────────

    [Fact]
    public async Task Editor_CanReachInventoryAdjust()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/inventory/1/adjust",
            role: "editor", body: new { delta = 1, reason = "测试" }));
        resp.StatusCode.Should().NotBe(HttpStatusCode.Forbidden, "editor 具备 wms:inventory:adjust");
    }

    [Fact]
    public async Task Editor_CannotCreateWarehouse()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/warehouse",
            role: "editor", body: new { }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, "主数据属于配置类");
    }

    [Fact]
    public async Task Editor_CannotManageCustoms()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/customs-products/validate",
            role: "editor", body: new { }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Editor_CannotEditDataScopeConfig()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/permissions/scopes",
            role: "editor", body: new { }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, "改数据范围等于自助提权");
    }

    // ── my-perms 与后端判定同源 ──────────────────────────

    [Fact]
    public async Task Admin_MyPerms_IsWildcard()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/wms/my-perms", userId: "1"));
        var data = (await resp.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("data");
        data.EnumerateArray().Select(x => x.GetString()).Should().Contain("*");
    }

    [Fact]
    public async Task Editor_MyPerms_HasOperationsButNotConfig()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/wms/my-perms", role: "editor"));
        var perms = (await resp.Content.ReadFromJsonAsync<JsonElement>(Json))
            .GetProperty("data").EnumerateArray().Select(x => x.GetString()!).ToList();

        perms.Should().Contain("wms:outbound:manage");
        perms.Should().Contain("wms:inventory:adjust");
        perms.Should().NotContain("wms:master:manage");
        perms.Should().NotContain("wms:customs:manage");
        perms.Should().NotContain("wms:scope:manage");
    }

    [Fact]
    public async Task Common_MyPerms_IsEmpty()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/wms/my-perms", role: "common"));
        (await resp.Content.ReadFromJsonAsync<JsonElement>(Json))
            .GetProperty("data").GetArrayLength().Should().Be(0);
    }

    // ── 纯函数解析 ───────────────────────────────────────

    [Fact]
    public void Resolve_Admin_GetsWildcardOnly()
    {
        var svc = new WmsPermissionService(new FakeAccessor());
        svc.Resolve(new[] { "admin" }, null).Should().Equal("*");
    }

    [Fact]
    public void Resolve_Editor_GetsOperatorSet()
    {
        var svc = new WmsPermissionService(new FakeAccessor());
        var perms = svc.Resolve(new[] { "editor" }, null);
        perms.Should().Contain(WmsPermissions.OutboundManage);
        perms.Should().Contain(WmsPermissions.StocktakeManage);
        perms.Should().NotContain(WmsPermissions.MasterManage);
        perms.Should().NotContain(WmsPermissions.BillingManage);
        perms.Should().NotContain(WmsPermissions.AuditManage);
    }

    [Fact]
    public void Resolve_UnknownRole_GetsNothing()
    {
        var svc = new WmsPermissionService(new FakeAccessor());
        svc.Resolve(new[] { "common" }, null).Should().BeEmpty();
        svc.Resolve(new[] { "future_role" }, null).Should().BeEmpty();
    }

    private sealed class FakeAccessor : Microsoft.AspNetCore.Http.IHttpContextAccessor
    {
        public Microsoft.AspNetCore.Http.HttpContext? HttpContext { get; set; }
    }
}
