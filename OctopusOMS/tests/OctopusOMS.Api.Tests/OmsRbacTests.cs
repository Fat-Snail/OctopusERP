using FluentAssertions;
using OctopusOMS.Api.Services;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>
/// OMS RBAC 落地回归。
///
/// 加固前订单、库存规则、售后、风控、订单规则、渠道同步都只有类级 [Authorize]：
/// 任何登录员工都能改订单状态、维护风控黑名单、编辑自动拆合规则、触发渠道拉单，
/// 甚至审批售后退款。本组测试锁住「读开放 / 履约作业给业务岗 / 策略与退款仅 admin」。
/// </summary>
public class OmsRbacTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public OmsRbacTests(OmsTestFactory factory) => _client = factory.CreateClient();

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

    [Fact]
    public async Task Anonymous_OrderList_Is401()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/order", anon: true));
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task CommonUser_CanReadOrders()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/order", role: "common"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK, "读端点保持登录即可，不打断日常查单");
    }

    [Theory]
    [InlineData("POST", "/api/order")]
    [InlineData("POST", "/api/risk/blacklist")]
    [InlineData("POST", "/api/order-rules")]
    [InlineData("POST", "/api/channel-sync/stock/1")]
    public async Task CommonUser_Write_IsDenied(string method, string url)
    {
        var resp = await _client.SendAsync(Req(new HttpMethod(method), url, role: "common", body: new { }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {url} 不应被普通员工调用");
    }

    [Fact]
    public async Task Editor_CanPayAndPushOrder()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/order/1/pay", role: "editor",
            body: new { amount = 1m }));
        // 断言 HTTP 200 而不是「NotBe(403)」：业务层错误也返回 200 + code=400，
        // 而路由写错是 404、权限拦下是 403 —— 三者可区分，不会因错 URL 假通过。
        resp.StatusCode.Should().Be(HttpStatusCode.OK, "oms:order:manage 属履约作业，应放行到业务层");
    }

    [Theory]
    [InlineData("POST", "/api/risk/blacklist")]
    [InlineData("POST", "/api/order-rules")]
    [InlineData("POST", "/api/channel-sync/sync/1")]
    public async Task Editor_CannotChangeStrategy(string method, string url)
    {
        var resp = await _client.SendAsync(Req(new HttpMethod(method), url, role: "editor", body: new { }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden,
            $"{method} {url} 改变的是「所有人怎么被对待」，属于策略层");
    }

    [Fact]
    public async Task Editor_CannotApproveAfterSaleRefund()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/after-sale/1/approve",
            role: "editor", body: new { note = "ok" }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, "退款审批单独一档 oms:refund:approve");
    }

    [Fact]
    public async Task Editor_CanProcessAfterSale()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/after-sale/1/process",
            role: "editor", body: new { note = "处理" }));
        resp.StatusCode.Should().Be(HttpStatusCode.OK,
            "oms:aftersale:manage 属履约作业，应放行到业务层（单号不存在也只是 code=400）");
    }

    [Fact]
    public async Task Editor_MyPerms_HasFulfillmentButNotStrategy()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/oms/my-perms", role: "editor"));
        var perms = (await resp.Content.ReadFromJsonAsync<JsonElement>(Json))
            .GetProperty("data").EnumerateArray().Select(x => x.GetString()!).ToList();

        perms.Should().Contain("oms:order:manage");
        perms.Should().Contain("oms:aftersale:manage");
        perms.Should().NotContain("oms:risk:manage");
        perms.Should().NotContain("oms:rule:manage");
        perms.Should().NotContain("oms:refund:approve");
    }

    [Fact]
    public async Task Admin_MyPerms_IsWildcard()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/oms/my-perms", userId: "1"));
        var data = (await resp.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("data");
        data.EnumerateArray().Select(x => x.GetString()).Should().Contain("*");
    }

    [Fact]
    public void Resolve_Admin_GetsWildcardOnly()
    {
        var svc = new OmsPermissionService(new FakeAccessor());
        svc.Resolve(new[] { "admin" }, null).Should().Equal("*");
    }

    [Fact]
    public void Resolve_Editor_GetsFulfillmentSet()
    {
        var svc = new OmsPermissionService(new FakeAccessor());
        var perms = svc.Resolve(new[] { "editor" }, null);
        perms.Should().Contain(OmsPermissions.OrderManage);
        perms.Should().Contain(OmsPermissions.InventoryManage);
        perms.Should().NotContain(OmsPermissions.RiskManage);
        perms.Should().NotContain(OmsPermissions.RefundApprove);
    }

    [Fact]
    public void Resolve_OtherRoles_GetNothing()
    {
        var svc = new OmsPermissionService(new FakeAccessor());
        svc.Resolve(new[] { "common" }, null).Should().BeEmpty();
        svc.Resolve(new[] { "customer" }, null).Should().BeEmpty();
    }

    [Fact]
    public async Task MyFieldAccess_FailsClosedWithoutSensitivePermission()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/oms/my-field-access", role: "common"));
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>(Json);
        json.GetProperty("data").GetProperty("canViewSensitive").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task MyFieldAccess_HonorsUmcPermissionClaim()
    {
        var req = Req(HttpMethod.Get, "/api/oms/my-field-access", role: "common");
        req.Headers.Add("X-Test-Permission", "system:user:sensitive:view");
        var resp = await _client.SendAsync(req);
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>(Json);
        json.GetProperty("data").GetProperty("canViewSensitive").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task MyPerms_UsesUnion_UmcPermissionClaim_ForRulesPage()
    {
        var req = Req(HttpMethod.Get, "/api/oms/my-perms", role: "common", userId: "510");
        req.Headers.Add("X-Test-Permission", "oms:rule:manage");
        var resp = await _client.SendAsync(req);
        using var json = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        json.RootElement.GetProperty("data").EnumerateArray().Select(x => x.GetString())
            .Should().Contain("oms:rule:manage", "权限来源 union 必须让 UMC 菜单按钮权限生效");
    }

    private sealed class FakeAccessor : Microsoft.AspNetCore.Http.IHttpContextAccessor
    {
        public Microsoft.AspNetCore.Http.HttpContext? HttpContext { get; set; }
    }
}
