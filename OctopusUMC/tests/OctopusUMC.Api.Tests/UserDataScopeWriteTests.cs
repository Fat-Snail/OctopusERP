using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;
using System.IO;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// 数据权限在**写端点**上的强制（提权路径回归）。
///
/// 背景：列表/详情早就按 DataScope 裁剪了，但写端点漏了同一判定，于是
/// 拥有 system:user:edit 的角色可以：
///   - PUT /api/system/user        改任意用户（含 admin）的邮箱/状态，并**重建其角色**
///   - PUT /api/system/user/status 禁用 admin → 拒绝服务
///   - PUT /api/system/user/authRole 给自己加 admin 角色
///   - PUT /api/system/user/resetPwd 重置 admin 密码 → 用 admin 登录，完整提权链
///   - GET /api/system/user/export 绕过列表裁剪导出全量 PII
///
/// 测试手法：**同一个人、同一个权限、只换目标用户**。
/// 先给 editor 授予对应的 F 按钮权限（证明不是功能权限在拦），
/// 再断言「改自己 200 / 改他人 403」——差异只能来自数据权限。
/// </summary>
public class UserDataScopeWriteTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly TestWebApplicationFactory _factory;

    // 种子：editor(5) 属行政部(5)，editor 角色 DataScope=3（本部门），部门内只有他自己
    private const int Self = 5;      // 范围内
    private const int Other = 1;     // admin，总裁办(2) → 范围外

    public UserDataScopeWriteTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    // ── 基建 ────────────────────────────────────────────────

    private static HttpRequestMessage Req(HttpMethod method, string url, int userId, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("X-Test-UserId", userId.ToString());
        if (body is not null) req.Content = JsonContent.Create(body);
        else if (method == HttpMethod.Put || method == HttpMethod.Post) req.Content = new StringContent("");
        return req;
    }

    private static async Task<int> CodeAsync(HttpResponseMessage resp)
    {
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("code").GetInt32();
    }

    /// <summary>
    /// 把某个 F 按钮权限授给 editor 角色(3)。
    /// TestAuthHandler 每请求查库，因此授权立即生效——这样才能确认后续 403
    /// 来自数据权限，而不是「本来就没这个功能权限」。
    /// </summary>
    private async Task GrantEditorMenuAsync(long menuId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (!db.RoleMenus.Any(rm => rm.RoleId == 3 && rm.MenuId == menuId))
        {
            db.RoleMenus.Add(new RoleMenu { RoleId = 3, MenuId = menuId });
            await db.SaveChangesAsync();
        }
    }

    /// <summary>导出需要 system:user:export，种子里没有这个 F 菜单，测试内补一个并授权。</summary>
    private async Task GrantEditorExportAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var menu = db.Menus.FirstOrDefault(m => m.Permission == "system:user:export");
        if (menu is null)
        {
            menu = new Menu
            {
                ParentId = 100, MenuName = "用户导出(测试)", MenuType = "F", Path = "",
                Permission = "system:user:export", OrderNum = 90, Status = 1, Visible = false,
            };
            db.Menus.Add(menu);
            await db.SaveChangesAsync();
        }
        if (!db.RoleMenus.Any(rm => rm.RoleId == 3 && rm.MenuId == menu.MenuId))
        {
            db.RoleMenus.Add(new RoleMenu { RoleId = 3, MenuId = menu.MenuId });
            await db.SaveChangesAsync();
        }
    }

    private static object UpdateBody(long userId, List<long> roleIds) => new
    {
        userId,
        userName = "editor",
        nickName = "改过的昵称",
        email = "editor@octopus.com",
        sex = "1",
        deptIds = new List<long> { 5 },
        postIds = new List<long>(),
        roleIds,
        status = 1,
    };

    // ── 提权路径 ────────────────────────────────────────────

    [Fact]
    public async Task Editor_CannotUpdateOutOfScopeUser()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/system/user", Self, UpdateBody(Other, new() { 3 })));
        (await CodeAsync(resp)).Should().Be(403, "改他人（含 admin）资料属于越权");
    }

    [Fact]
    public async Task Editor_CannotGrantAdminRoleToSelfViaUpdate()
    {
        // 关键用例：PUT /api/system/user 会重建 UserRoles，而 authRole 端点早就拦了
        // 「非 admin 不得授予 admin」——两条路写同一张表，必须同样拦住。
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/system/user", Self, UpdateBody(Self, new() { 1 })));
        (await CodeAsync(resp)).Should().Be(403, "update 路径同样不得把 admin 角色加给自己");
    }

    [Fact]
    public async Task Editor_CanUpdateSelf_WithNonAdminRole()
    {
        // 对照：同一人、同一权限，只把目标换成自己 → 必须放行。
        // 若这里也 403，说明上面那条其实是「权限没配」造成的假阳性。
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/system/user", Self, UpdateBody(Self, new() { 3 })));
        (await CodeAsync(resp)).Should().Be(200);
    }

    [Fact]
    public async Task Editor_CannotAssignOutOfScopeDept()
    {
        // 把自己挂到范围外的部门（技术部=3）同样应拒绝
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/system/user", Self, new
        {
            userId = (long)Self, userName = "editor", nickName = "n", email = "e@octopus.com",
            sex = "1", deptIds = new List<long> { 3 }, postIds = new List<long>(),
            roleIds = new List<long> { 3 }, status = 1,
        }));
        (await CodeAsync(resp)).Should().Be(403, "部门也必须在数据范围内");
    }

    [Fact]
    public async Task Editor_CannotDisableAdminAccount()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/system/user/status", Self,
            new { userId = (long)Other, status = 0 }));
        (await CodeAsync(resp)).Should().Be(403, "禁用他人账号（含 admin）= 拒绝服务");
    }

    [Fact]
    public async Task Editor_CannotBindAdminRoleViaAuthRole()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/system/user/authRole?userId=5&roleIds=1", Self));
        (await CodeAsync(resp)).Should().Be(403);
    }

    [Fact]
    public async Task Editor_CannotReadAdminAuthRole()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/system/user/authRole/1", Self));
        (await CodeAsync(resp)).Should().Be(403, "他人已绑定角色属于敏感信息");
    }

    [Fact]
    public async Task Editor_CannotResetAdminPassword_EvenWhenGranted()
    {
        await GrantEditorMenuAsync(1005); // system:user:resetPwd

        // 先证明「重置自己」可行 → 权限确实已到位
        var self = await _client.SendAsync(Req(HttpMethod.Put, "/api/system/user/resetPwd", Self,
            new { userId = (long)Self, newPassword = "Self@12345" }));
        (await CodeAsync(self)).Should().Be(200);

        // 再证明「重置 admin」被数据权限拦下 → 完整提权链被切断
        var other = await _client.SendAsync(Req(HttpMethod.Put, "/api/system/user/resetPwd", Self,
            new { userId = (long)Other, newPassword = "Pwned@12345" }));
        (await CodeAsync(other)).Should().Be(403, "能重置他人密码等于能登录他人账号");
    }

    [Fact]
    public async Task Editor_CannotDeleteOthers_EvenWhenGranted()
    {
        await GrantEditorMenuAsync(1004); // system:user:delete
        var resp = await _client.SendAsync(Req(HttpMethod.Delete, "/api/system/user/1", Self));
        (await CodeAsync(resp)).Should().Be(403);
    }

    [Fact]
    public async Task Admin_CanResetOthersPassword()
    {
        // 正向对照：admin（DataScope=全部）走同一条路径必须成功，
        // 否则上面的 403 可能只是端点本身坏了。
        var resp = await _client.SendAsync(Req(HttpMethod.Put, "/api/system/user/resetPwd", 1,
            new { userId = 2L, newPassword = "Admin@12345" }));
        (await CodeAsync(resp)).Should().Be(200);
    }

    // ── 导出绕过裁剪 ────────────────────────────────────────

    private async Task<int> ExportRowCountAsync(int userId)
    {
        var req = Req(HttpMethod.Get, "/api/system/user/export", userId);
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var bytes = await resp.Content.ReadAsByteArrayAsync();

        using var ms = new MemoryStream(bytes);
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheets.First();
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        return last - 1; // 去掉表头
    }

    [Fact]
    public async Task Editor_Export_IsTrimmedToOwnScope()
    {
        await GrantEditorExportAsync();

        // 列表里 editor 只能看到 1 条（自己）；导出如果没接同一套裁剪，
        // 就会把全量用户连邮箱手机号一起带走。
        (await ExportRowCountAsync(Self)).Should().Be(1, "导出必须与列表同一数据范围");
        (await ExportRowCountAsync(1)).Should().BeGreaterThan(1, "admin 不受限");
    }
}
