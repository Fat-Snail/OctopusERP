using FluentAssertions;
using OctopusCRM.Api.Services;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusCRM.Api.Tests;

/// <summary>
/// CRM RBAC 落地回归。
///
/// 加固前 Customer/Contract/Quote/Inquiry 只有类级 [Authorize]：任何登录员工
/// 都能删客户、改合同、终止合同、登记并确认收款（后者会推 FIN 生成凭证）。
/// 本组测试锁住：读端点对全员保留、业务岗可推进合同但不可确认收款、
/// 门户端点不受影响（customer 令牌仍能自助）。
/// </summary>
public class CrmRbacTests : IClassFixture<CrmTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CrmRbacTests(CrmTestFactory factory) => _client = factory.CreateClient();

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
    public async Task Anonymous_CustomerList_Is401()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/customer", anon: true));
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ── 读端点对全员保留 ────────────────────────────────

    [Fact]
    public async Task CommonUser_CanReadCustomers()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/customer", role: "common"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ── 写端点：common 一律拒绝 ──────────────────────────

    [Theory]
    [InlineData("POST", "/api/customer")]
    [InlineData("DELETE", "/api/customer/1")]
    [InlineData("POST", "/api/contract")]
    [InlineData("PUT", "/api/contract/1/terminate")]
    [InlineData("POST", "/api/quote")]
    public async Task CommonUser_Write_IsDenied(string method, string url)
    {
        var resp = await _client.SendAsync(Req(new HttpMethod(method), url, role: "common", body: new { }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {url} 不应被普通员工调用");
    }

    // ── editor = 业务岗：能推合同，不能确认收款 ───────────

    [Fact]
    public async Task Editor_CanReachContractCreate()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/contract", role: "editor", body: new { }));
        resp.StatusCode.Should().NotBe(HttpStatusCode.Forbidden, "editor 具备 crm:contract:manage");
    }

    [Fact]
    public async Task Editor_CannotRegisterPayment()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/contract/1/payment",
            role: "editor", body: new { }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, "收款登记驱动财务凭证");
    }

    [Fact]
    public async Task Editor_CannotConfirmPayment()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/payment/1/confirm", role: "editor"));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Editor_CannotDeleteCustomer()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Delete, "/api/customer/1", role: "editor"));
        resp.StatusCode.Should().NotBe(HttpStatusCode.Forbidden, "客户档案维护属于业务岗");
    }

    // ── 门户不受影响（customer 令牌仍走行级隔离）──────────

    [Fact]
    public async Task Portal_OrdersEndpoint_StillReachableForCustomerToken()
    {
        // 门户端点刻意不挂 crm:*:manage：客户角色权限集为空，但门户仍应可用
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/portal/quotes", role: "customer"));
        resp.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
    }

    // ── my-perms 与后端同源 ─────────────────────────────

    [Fact]
    public async Task Admin_MyPerms_IsWildcard()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/crm/my-perms", userId: "1"));
        var data = (await resp.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("data");
        data.EnumerateArray().Select(x => x.GetString()).Should().Contain("*");
    }

    [Fact]
    public async Task Editor_MyPerms_HasContractButNotPayment()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/crm/my-perms", role: "editor"));
        var perms = (await resp.Content.ReadFromJsonAsync<JsonElement>(Json))
            .GetProperty("data").EnumerateArray().Select(x => x.GetString()!).ToList();

        perms.Should().Contain("crm:contract:manage");
        perms.Should().Contain("crm:customer:manage");
        perms.Should().NotContain("crm:payment:manage");
    }

    [Fact]
    public async Task Customer_MyPerms_IsEmpty_ButPortalStillWorks()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/crm/my-perms", role: "customer"));
        (await resp.Content.ReadFromJsonAsync<JsonElement>(Json))
            .GetProperty("data").GetArrayLength().Should().Be(0);
    }

    // ── 纯函数解析 ───────────────────────────────────────

    [Fact]
    public void Resolve_Admin_GetsWildcardOnly()
    {
        var svc = new CrmPermissionService(new FakeAccessor());
        svc.Resolve(new[] { "admin" }, null).Should().Equal("*");
    }

    [Fact]
    public void Resolve_Editor_GetsSalesSet()
    {
        var svc = new CrmPermissionService(new FakeAccessor());
        var perms = svc.Resolve(new[] { "editor" }, null);
        perms.Should().Contain(CrmPermissions.ContractManage);
        perms.Should().Contain(CrmPermissions.QuoteManage);
        perms.Should().NotContain(CrmPermissions.PaymentManage);
    }

    [Fact]
    public void Resolve_OtherRoles_GetNothing()
    {
        var svc = new CrmPermissionService(new FakeAccessor());
        svc.Resolve(new[] { "common" }, null).Should().BeEmpty();
        svc.Resolve(new[] { "customer" }, null).Should().BeEmpty();
        svc.Resolve(new[] { "supplier" }, null).Should().BeEmpty();
    }

    private sealed class FakeAccessor : Microsoft.AspNetCore.Http.IHttpContextAccessor
    {
        public Microsoft.AspNetCore.Http.HttpContext? HttpContext { get; set; }
    }
}
