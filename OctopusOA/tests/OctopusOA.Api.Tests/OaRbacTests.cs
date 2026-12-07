using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OctopusOA.Api.Persistence;
using OctopusOA.Api.Services;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOA.Api.Tests;

/// <summary>
/// OA 本地 RBAC 回归。
/// 种子角色（OaDbSeeder）：admin(1)=oa_admin，zhangsan(2)=oa_user，lisi(3)=oa_user。
/// 重点是「管理类端点必须被服务端拦住」——此前只有前端藏菜单，后端零校验，
/// 任何登录员工都能 PUT /api/oa/user/&#123;id&#125;/roles 把自己提成 oa_admin。
/// </summary>
public class OaRbacTests : IClassFixture<OATestFactory>
{
    private readonly OATestFactory _factory;
    private readonly HttpClient _client;

    public OaRbacTests(OATestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private HttpRequestMessage Req(HttpMethod method, string url, string userId, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        req.Headers.Add("X-Test-UserId", userId);
        return req;
    }

    private static int CodeOf(HttpResponseMessage resp)
    {
        using var doc = JsonDocument.Parse(resp.Content.ReadAsStringAsync().Result);
        return doc.RootElement.GetProperty("code").GetInt32();
    }

    private static async Task<List<string>> PermsOfAsync(HttpResponseMessage resp)
    {
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("data").EnumerateArray()
            .Select(x => x.GetString()!).ToList();
    }

    // ── 纯函数：角色 → 权限 ─────────────────────────────────

    [Fact]
    public void Resolve_PlatformAdmin_GetsWildcard()
    {
        var perms = OaPermissions.Resolve(["admin"], []);
        perms.Should().Contain(OaPermissions.All);
        OaPermissions.Allows(perms, OaPermissions.TemplateEdit).Should().BeTrue();
    }

    [Fact]
    public void Resolve_Manager_CanReviewButNotConfigure()
    {
        var perms = OaPermissions.Resolve(["common"], ["oa_manager"]);
        OaPermissions.Allows(perms, OaPermissions.EmployeeReview).Should().BeTrue();
        OaPermissions.Allows(perms, OaPermissions.EmployeeRead).Should().BeTrue();
        OaPermissions.Allows(perms, OaPermissions.TemplateEdit).Should().BeFalse("模板属于系统配置");
        OaPermissions.Allows(perms, OaPermissions.OaRoleAssign).Should().BeFalse("角色分配只给管理员");
    }

    [Fact]
    public void Resolve_UnknownRoles_FallsBackToDailyUseOnly()
    {
        // 没有任何可识别角色（新用户从没打开过 OA）：能办公，不能改配置
        var perms = OaPermissions.Resolve(["common"], []);
        OaPermissions.Allows(perms, OaPermissions.RequestUse).Should().BeTrue();
        OaPermissions.Allows(perms, OaPermissions.FlowDesign).Should().BeFalse();
        OaPermissions.Allows(perms, OaPermissions.OaRoleAssign).Should().BeFalse();
    }

    // ── 端到端：管理端点拦截 ────────────────────────────────

    [Fact]
    public async Task Admin_CanCreateTemplate()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/approval/template", "1", new
        {
            TemplateName = "RBAC 测试模板",
            TemplateCode = $"rbac_admin_{Guid.NewGuid():N}"[..20],
            Description = "管理员可建",
            FormSchema = """{"fields":[]}""",
            Status = 1
        }));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task PlainEmployee_CannotCreateTemplate()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/approval/template", "2", new
        {
            TemplateName = "越权模板",
            TemplateCode = "rbac_hack",
            FormSchema = """{"fields":[]}""",
            Status = 1
        }));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        CodeOf(resp).Should().Be(403);
    }

    [Fact]
    public async Task PlainEmployee_CannotAssignOaRoles_SelfEscalationBlocked()
    {
        // 这是本次加固的核心用例：普通员工把自己提成 oa_admin 必须被拒
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/oa/user/2/roles", "2",
            new { OaRoles = new[] { "oa_admin" } }));

        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 且数据库里的角色确实没被改动
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OaDbContext>();
        var u = db.SyncUsers.First(x => x.UmcUserId == 2);
        u.OaRoles.Should().NotContain("oa_admin");
    }

    [Fact]
    public async Task PlainEmployee_CannotReadEmployeeRoster()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/employee/list", "2"));
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden, "花名册属于 HR 职能");
    }

    [Fact]
    public async Task Manager_CanConfirmEmployee_ButNotDesignFlow()
    {
        // 把 lisi(3) 提升为主管（由管理员身份操作，验证正常路径）
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OaDbContext>();
            var u = db.SyncUsers.First(x => x.UmcUserId == 3);
            u.OaRoles = ["oa_manager"];
            db.SaveChanges();
        }

        var roster = await _client.SendAsync(Req(HttpMethod.Get, "/api/employee/list", "3"));
        roster.StatusCode.Should().Be(HttpStatusCode.OK, "主管可查看花名册");

        var design = await _client.SendAsync(Req(HttpMethod.Post, "/api/flow/definitions", "3",
            new { Id = 0, Code = "rbac_flow", Name = "越权流程", GraphJson = "{}" }));
        design.StatusCode.Should().Be(HttpStatusCode.Forbidden, "流程设计只给管理员");
    }

    [Fact]
    public async Task MyPerms_ReturnsDailyPerms_ForPlainEmployee()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/oa/my-perms", "2"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var list = await PermsOfAsync(resp);
        list.Should().Contain(OaPermissions.RequestUse);
        list.Should().NotContain(OaPermissions.All);
        list.Should().NotContain(OaPermissions.TemplateEdit);
    }

    [Fact]
    public async Task MyPerms_ReturnsWildcard_ForAdmin()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/oa/my-perms", "1"));
        var list = await PermsOfAsync(resp);
        list.Should().Contain(OaPermissions.All);
    }

    [Fact]
    public async Task PlainEmployee_CanStillSubmitRequest()
    {
        // 反向保障：收紧管理类不能把日常办公一起锁死
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/approval/submit", "2", new
        {
            TemplateId = 1,
            Title = "RBAC 日常可用性",
            FormData = """{"days":1,"reason":"普通员工应能正常发起"}""",
        }));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        CodeOf(resp).Should().Be(200);
    }
}
