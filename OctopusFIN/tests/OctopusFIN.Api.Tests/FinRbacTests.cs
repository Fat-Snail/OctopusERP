using FluentAssertions;
using OctopusFIN.Api.Services;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

/// <summary>
/// FIN RBAC 落地回归。
///
/// 此前 FIN 只有类级 [Authorize]：任何登录员工都能过账/作废凭证、关账、改科目、
/// 报税、对账。本组测试锁定「未登录 401 / 越权 403 / editor 记账但不能关账」，
/// 并覆盖纯函数解析，避免以后回退成假 RBAC。
/// </summary>
public class FinRbacTests : IClassFixture<FinTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public FinRbacTests(FinTestFactory factory) => _client = factory.CreateClient();

    private static HttpRequestMessage Req(HttpMethod m, string url, string? role = null,
        string? userId = null, bool anon = false)
    {
        var req = new HttpRequestMessage(m, url);
        if (anon) req.Headers.Add("X-Test-Anonymous", "1");
        if (userId is not null) req.Headers.Add("X-Test-UserId", userId);
        if (role is not null) req.Headers.Add("X-Test-Role", role);
        return req;
    }

    private static async Task<int> CodeAsync(HttpResponseMessage resp)
    {
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("code").GetInt32();
    }

    // ── 未认证：401 ────────────────────────────────────────

    [Fact]
    public async Task Anonymous_VoucherList_Is401()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/voucher", anon: true));
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ── 普通员工：财务不对外开放 ────────────────────────────

    [Fact]
    public async Task CommonUser_VoucherList_IsDenied()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/voucher", role: "common"));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CodeAsync(resp)).Should().Be(403);
    }

    [Fact]
    public async Task CommonUser_MyPerms_IsEmpty()
    {
        // userId 用 99：不在 fin_user_role 角色镜像表内。
        // （sub=1 在契约里映射为 ceo，真实系统中 sub=1 的平台角色必然是 admin；
        //  用 sub=1 + role=common 会构造出矛盾身份，本地角色表按 userId 命中后不再为空。）
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/fin/my-perms", role: "common", userId: "99"));
        resp.EnsureSuccessStatusCode();
        var list = await resp.Content.ReadFromJsonAsync<JsonElement>(Json);
        list.GetProperty("data").GetArrayLength().Should().Be(0, "财务不是全员系统，common 应零权限");
    }

    // ── 记账员（editor）：可记账，不可关账/作废 ──────────────

    [Fact]
    public async Task Editor_CanReadVouchers()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/voucher", role: "editor"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await CodeAsync(resp)).Should().Be(200);
    }

    [Fact]
    public async Task Editor_CannotClosePeriod()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/period/1/close", role: "editor"));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Editor_CannotVoidVoucher()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/voucher/1/void", role: "editor"));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Editor_CannotManageChartOfAccounts()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/account", role: "editor"));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Editor_MyPerms_HasPostingButNotClosing()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/fin/my-perms", role: "editor"));
        var data = (await resp.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("data");
        var perms = data.EnumerateArray().Select(x => x.GetString()!).ToList();

        perms.Should().Contain("fin:voucher:post");
        perms.Should().Contain("fin:report:read");
        perms.Should().NotContain("fin:period:close");
        perms.Should().NotContain("fin:voucher:void");
        perms.Should().NotContain("*");
    }

    // ── admin：全量 ────────────────────────────────────────

    [Fact]
    public async Task Admin_MyPerms_IsWildcard()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/fin/my-perms", userId: "1"));
        var data = (await resp.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("data");
        data.EnumerateArray().Select(x => x.GetString()).Should().Contain("*");
    }

    [Fact]
    public async Task Admin_CanReadReports()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/reports/trial-balance?periodId=1", userId: "1"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── 纯函数解析：不起 HTTP，锁住角色映射本身 ──────────────

    [Fact]
    public void Resolve_Admin_GetsWildcardOnly()
    {
        var svc = new FinPermissionService(new FakeHttpContextAccessor());
        var perms = svc.Resolve(new[] { "admin" }, null);
        perms.Should().Equal("*");
    }

    [Fact]
    public void Resolve_Editor_GetsBookkeeperSet()
    {
        var svc = new FinPermissionService(new FakeHttpContextAccessor());
        var perms = svc.Resolve(new[] { "editor" }, null);
        perms.Should().Contain(FinPermissions.VoucherPost);
        perms.Should().NotContain(FinPermissions.PeriodClose);
        perms.Should().NotContain(FinPermissions.VoucherVoid);
        perms.Should().NotContain(FinPermissions.BankManage);
    }

    [Fact]
    public void Resolve_CommonAndUnknown_GetNothing()
    {
        var svc = new FinPermissionService(new FakeHttpContextAccessor());
        // common 显式映射为空；未知角色走兜底（也是空）——财务不默认放行任何人
        svc.Resolve(new[] { "common" }, null).Should().BeEmpty();
        svc.Resolve(new[] { "customer" }, null).Should().BeEmpty();
        svc.Resolve(new[] { "some_future_role" }, null).Should().BeEmpty();
    }

    private sealed class FakeHttpContextAccessor : Microsoft.AspNetCore.Http.IHttpContextAccessor
    {
        public Microsoft.AspNetCore.Http.HttpContext? HttpContext { get; set; }
    }
}
