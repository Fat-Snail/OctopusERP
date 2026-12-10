using FluentAssertions;
using OctopusMES.Api.Services;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;

namespace OctopusMES.Api.Tests;

/// <summary>
/// MES RBAC 落地回归。
///
/// 加固前 MES 各控制器只有类级 [Authorize]（外加少数命名策略）：任何登录员工
/// 都能派工报工、发布排产、创建采购单、维护供应商与工艺配置。
/// 本组测试锁住：读端点全员保留、车间作业给 editor、采购/供应商/工艺配置仅
/// admin，且供应商门户不受影响。
/// </summary>
public class MesRbacTests : IClassFixture<MesTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public MesRbacTests(MesTestFactory factory) => _client = factory.CreateClient();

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

    // ── 匿名 ────────────────────────────────────────────

    [Fact]
    public async Task Anonymous_WorkOrderList_Is401()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/workorder", anon: true));
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ── 读端点对全员保留 ────────────────────────────────

    [Fact]
    public async Task CommonUser_CanReadWorkOrders()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/workorder", role: "common"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── common 不能写 ───────────────────────────────────

    [Theory]
    [InlineData("POST", "/api/workorder")]
    [InlineData("POST", "/api/scheduling/plans")]
    [InlineData("POST", "/api/purchase")]
    [InlineData("POST", "/api/supplier")]
    public async Task CommonUser_Write_IsDenied(string method, string url)
    {
        var resp = await _client.SendAsync(Req(new HttpMethod(method), url, role: "common", body: new { }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {url} 不应被普通员工调用");
    }

    // ── editor = 车间作业岗 ─────────────────────────────

    [Fact]
    public async Task Editor_CanReachWorkOrderCreate()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/workorder", role: "editor", body: new { }));
        resp.StatusCode.Should().NotBe(HttpStatusCode.Forbidden, "editor 具备 mes:workorder:manage");
    }

    [Fact]
    public async Task Editor_CanPublishSchedule()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/scheduling/plans/1/publish",
            role: "editor", body: new { }));
        resp.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("POST", "/api/purchase")]
    [InlineData("POST", "/api/supplier")]
    [InlineData("POST", "/api/mes-products/initialize")]
    public async Task Editor_CannotTouchConfigOrPurchase(string method, string url)
    {
        var resp = await _client.SendAsync(Req(new HttpMethod(method), url, role: "editor", body: new { }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden,
            $"{method} {url} 属于配置/资金类，当前仅 admin");
    }

    // ── 供应商门户不受影响 ──────────────────────────────

    [Fact]
    public async Task SupplierToken_CanStillUsePortalEndpoints()
    {
        // 门户靠 sub→supplier 行级隔离，不参与 mes:*:manage
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/portal/qualifications", role: "supplier"));
        resp.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
    }

    // ── my-perms 与后端同源 ─────────────────────────────

    [Fact]
    public async Task Admin_MyPerms_IsWildcard()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/mes/my-perms", userId: "1"));
        var data = (await resp.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("data");
        data.EnumerateArray().Select(x => x.GetString()).Should().Contain("*");
    }

    [Fact]
    public async Task Editor_MyPerms_HasShopFloorButNotConfig()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/mes/my-perms", role: "editor"));
        var perms = (await resp.Content.ReadFromJsonAsync<JsonElement>(Json))
            .GetProperty("data").EnumerateArray().Select(x => x.GetString()!).ToList();

        perms.Should().Contain("mes:workorder:manage");
        perms.Should().Contain("mes:schedule:manage");
        perms.Should().NotContain("mes:purchase:manage");
        perms.Should().NotContain("mes:supplier:manage");
        perms.Should().NotContain("mes:product:manage");
    }

    [Fact]
    public async Task Common_MyPerms_IsEmpty()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/mes/my-perms", role: "common"));
        (await resp.Content.ReadFromJsonAsync<JsonElement>(Json))
            .GetProperty("data").GetArrayLength().Should().Be(0);
    }

    // ── 纯函数解析 ───────────────────────────────────────

    [Fact]
    public void Resolve_Admin_GetsWildcardOnly()
    {
        var svc = new MesPermissionService(new FakeAccessor());
        svc.Resolve(new[] { "admin" }, null).Should().Equal("*");
    }

    [Fact]
    public void Resolve_Editor_GetsShopFloorSet()
    {
        var svc = new MesPermissionService(new FakeAccessor());
        var perms = svc.Resolve(new[] { "editor" }, null);
        perms.Should().Contain(MesPermissions.WorkOrderManage);
        perms.Should().Contain(MesPermissions.TeamManage);
        perms.Should().NotContain(MesPermissions.PurchaseManage);
    }

    [Fact]
    public void Resolve_OtherRoles_GetNothing()
    {
        var svc = new MesPermissionService(new FakeAccessor());
        svc.Resolve(new[] { "common" }, null).Should().BeEmpty();
        svc.Resolve(new[] { "supplier" }, null).Should().BeEmpty();
    }

    [Fact]
    public async Task MyFieldAccess_FailsClosedWithoutSensitivePermission()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/mes/my-field-access", role: "common"));
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>(Json);
        json.GetProperty("data").GetProperty("canViewSensitive").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task MyFieldAccess_HonorsUmcPermissionClaim()
    {
        var req = Req(HttpMethod.Get, "/api/mes/my-field-access", role: "common");
        req.Headers.Add("X-Test-Permission", "system:user:sensitive:view");
        var resp = await _client.SendAsync(req);
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>(Json);
        json.GetProperty("data").GetProperty("canViewSensitive").GetBoolean().Should().BeTrue();
    }

    private sealed class FakeAccessor : Microsoft.AspNetCore.Http.IHttpContextAccessor
    {
        public Microsoft.AspNetCore.Http.HttpContext? HttpContext { get; set; }
    }
}
