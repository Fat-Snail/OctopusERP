using FluentAssertions;
using OctopusHRM.Api.Services;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusHRM.Api.Tests;

/// <summary>
/// HRM RBAC 落地回归。
///
/// 加固前员工档案、假期余额、KPI、薪资核算都只有类级 [Authorize]：任何登录
/// 员工都能新建/离职员工、调整他人假期余额、启动薪资核算并「审批发薪」。
/// 本组测试同时锁住一个反向要求：KPI 提交是评审人本人的动作，不能被收紧堵死。
/// </summary>
public class HrmRbacTests : IClassFixture<HrmTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public HrmRbacTests(HrmTestFactory factory) => _client = factory.CreateClient();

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
    public async Task Anonymous_EmployeeList_Is401()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/employee", anon: true));
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("POST", "/api/employee")]
    [InlineData("PUT", "/api/employee/1/resign")]
    [InlineData("PUT", "/api/leave/balance")]
    [InlineData("POST", "/api/kpi")]
    [InlineData("POST", "/api/payroll/start")]
    [InlineData("PUT", "/api/payroll/1/approve-pay")]
    public async Task NonAdmin_Write_IsDenied(string method, string url)
    {
        // HRM 的写动作当前仅 admin：common 与 editor 都应被拦
        foreach (var role in new[] { "common", "editor" })
        {
            var resp = await _client.SendAsync(Req(new HttpMethod(method), url, role: role, body: new { }));
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden,
                $"{role} 不应能调用 {method} {url}（薪资与员工档案敏感）");
        }
    }

    [Theory]
    [InlineData("/api/employee")]
    [InlineData("/api/employee/1")]
    [InlineData("/api/payroll")]
    [InlineData("/api/payroll/1")]
    [InlineData("/api/leave/balance/2")]
    [InlineData("/api/kpi/2")]
    public async Task NonAdmin_Read_IsDenied(string url)
    {
        foreach (var role in new[] { "common", "editor" })
        {
            var resp = await _client.SendAsync(Req(HttpMethod.Get, url, role: role));
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden,
                $"{role} 没有 HRM 页面授权，不能直接输 URL 或调读接口拿到员工/薪资数据");
        }
    }

    [Fact]
    public async Task UmcPageViewPermission_AllowsEmployeeRead()
    {
        var req = Req(HttpMethod.Get, "/api/employee", role: "common", userId: "510");
        req.Headers.Add("X-Test-Permission", HrmPermissions.EmployeeView);
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task KpiSubmit_StaysOpenToReviewers()
    {
        // 提交评分按 sub 定位评审人本人，收紧会把正常评审流程堵死
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/kpi/1/submit",
            role: "common", body: new { score = 80, comment = "ok" }));
        resp.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Admin_CanReachPayrollStart()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/payroll/start",
            userId: "1", body: new { }));
        resp.StatusCode.Should().NotBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Editor_MyPerms_IsEmpty_UntilLocalHrRolesExist()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/hrm/my-perms", role: "editor"));
        (await resp.Content.ReadFromJsonAsync<JsonElement>(Json))
            .GetProperty("data").GetArrayLength().Should().Be(0,
                "editor（编辑员）语义不覆盖 HR/薪酬，先全部收紧");
    }

    [Fact]
    public async Task Admin_MyPerms_IsWildcard()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/hrm/my-perms", userId: "1"));
        var data = (await resp.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("data");
        data.EnumerateArray().Select(x => x.GetString()).Should().Contain("*");
    }

    [Fact]
    public void Resolve_Admin_GetsWildcardOnly()
    {
        var svc = new HrmPermissionService(new FakeAccessor());
        svc.Resolve(new[] { "admin" }, null).Should().Equal("*");
    }

    [Fact]
    public void Resolve_EditorAndCommon_GetNothing()
    {
        var svc = new HrmPermissionService(new FakeAccessor());
        svc.Resolve(new[] { "editor" }, null).Should().BeEmpty();
        svc.Resolve(new[] { "common" }, null).Should().BeEmpty();
    }

    [Fact]
    public async Task MyFieldAccess_FailsClosedWithoutSensitivePermission()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/hrm/my-field-access", role: "common"));
        var json = await resp.Content.ReadFromJsonAsync<JsonElement>(Json);
        json.GetProperty("data").GetProperty("canViewSensitive").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task MyFieldAccess_HonorsUmcPermissionClaim()
    {
        var req = Req(HttpMethod.Get, "/api/hrm/my-field-access", role: "common");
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
