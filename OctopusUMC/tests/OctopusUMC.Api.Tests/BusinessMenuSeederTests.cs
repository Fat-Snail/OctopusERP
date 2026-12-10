using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OctopusUMC.Api.DTOs;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// MENU_UPGRADE_PLAN P0 — 业务系统菜单登记与按系统下发。
///
/// 验证：
/// - Seeder 把 8 个系统的菜单与权限码写入 UMC，且 SystemCode 正确
/// - my-routes?system=xxx 只返回该系统的菜单树
/// - 角色授权按系统局部替换，不清空其它系统
/// - Seeder 幂等（重复执行不产生重复数据）
/// </summary>
public class BusinessMenuSeederTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public BusinessMenuSeederTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private ApplicationDbContext NewDb()
    {
        var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    }

    [Fact]
    public void Seed_RegistersAllEightSystems_WithIsolatedCodes()
    {
        using var db = NewDb();
        var codes = db.Menus.Where(m => m.SystemCode != "umc")
            .Select(m => m.SystemCode).Distinct().OrderBy(x => x).ToList();

        codes.Should().BeEquivalentTo(
            ["wms", "oa", "mes", "oms", "plm", "fin", "crm", "hrm"]);
    }

    [Fact]
    public void Seed_RegistersPermissions_ForEverySystem()
    {
        using var db = NewDb();
        var perms = db.Menus.Where(m => m.MenuType == "F" && m.SystemCode != "umc"
                                        && m.Permission != null)
            .Select(m => m.SystemCode + ":" + m.Permission).ToList();

        perms.Should().Contain("wms:wms:inbound:manage");
        perms.Should().Contain("fin:fin:voucher:post");
        perms.Should().Contain("oa:oa:user:role");
        perms.Should().Contain("hrm:hrm:payroll:manage");
        perms.Count.Should().BeGreaterThanOrEqualTo(80);
    }

    [Fact]
    public void Seeder_IsIdempotent()
    {
        using var db = NewDb();
        var before = db.Menus.Count(m => m.SystemCode == "wms");
        BusinessMenuSeeder.Seed(db);
        var after = db.Menus.Count(m => m.SystemCode == "wms");
        after.Should().Be(before);
    }

    private static void CollectCodes(JsonElement node, List<string> codes)
    {
        codes.Add(node.GetProperty("systemCode").GetString()!);
        if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            foreach (var child in children.EnumerateArray())
                CollectCodes(child, codes);
    }

    [Theory]
    [InlineData("wms", "库存看板")]
    [InlineData("fin", "财务概览")]
    [InlineData("oa", "待我审批")]
    public async Task MyRoutes_SystemFilter_ReturnsOnlyThatSystem(string system, string expected)
    {
        var resp = await _client.GetAsync($"/api/system/menu/my-routes?system={system}");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>();
        doc.GetProperty("code").GetInt32().Should().Be(200);

        var data = doc.GetProperty("data");
        data.GetRawText().Should().Contain(expected);

        var codes = new List<string>();
        foreach (var root in data.EnumerateArray()) CollectCodes(root, codes);
        codes.Should().NotBeEmpty();
        codes.Should().OnlyContain(c => c == system);
    }

    [Fact]
    public async Task MyRoutes_Default_StillReturnsUmcMenus()
    {
        var resp = await _client.GetAsync("/api/system/menu/my-routes");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>();
        var json = doc.GetProperty("data").GetRawText();
        json.Should().Contain("用户管理");
        json.Should().NotContain("库存看板");
    }

    [Fact]
    public async Task MyRoutes_UnknownSystem_FallsBackToUmc()
    {
        var resp = await _client.GetAsync("/api/system/menu/my-routes?system=not-a-system");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>();
        doc.GetProperty("data").GetRawText().Should().Contain("用户管理");
    }

    [Fact]
    public async Task BindMenu_BySystem_DoesNotClearOtherSystems()
    {
        using var db = NewDb();
        var editor = db.Roles.First(r => r.RoleKey == "editor");
        var umcUserMenu = db.Menus.First(m => m.SystemCode == "umc" && m.Permission == "system:user:list");
        var wmsInbound = db.Menus.First(m => m.SystemCode == "wms" && m.Permission == "wms:inbound:manage");

        // 清掉种子里已有的授权，避免唯一约束冲突
        var existing = db.RoleMenus.Where(rm => rm.RoleId == editor.RoleId).ToList();
        db.RoleMenus.RemoveRange(existing);
        db.SaveChanges();

        // 先给 editor 授权 UMC 的菜单
        db.RoleMenus.Add(new RoleMenu { RoleId = editor.RoleId, MenuId = umcUserMenu.MenuId });
        db.RoleMenus.Add(new RoleMenu { RoleId = editor.RoleId, MenuId = wmsInbound.MenuId });
        db.SaveChanges();

        // 只提交 WMS 系统
        var resp = await _client.PostAsJsonAsync("/api/system/role/menu", new
        {
            RoleId = editor.RoleId,
            SystemCode = "wms",
            MenuIds = new[] { wmsInbound.MenuId },
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        // UMC 授权必须保留
        using var verify = NewDb();
        verify.RoleMenus.Any(rm => rm.RoleId == editor.RoleId && rm.MenuId == umcUserMenu.MenuId)
            .Should().BeTrue("按系统替换不能清掉其它系统的授权");
        verify.RoleMenus.Any(rm => rm.RoleId == editor.RoleId && rm.MenuId == wmsInbound.MenuId)
            .Should().BeTrue();
    }

    /// <summary>
    /// 回归：P0 之前创建的 UMC 菜单在新增列时被回填成空串，
    /// 不能被 SystemCode='umc' 过滤掉（否则超管侧边栏全空）。
    /// </summary>
    [Fact]
    public async Task LegacyMenus_WithEmptySystemCode_AreVisibleAsUmc()
    {
        using var db = NewDb();
        const long legacyId = 999001;
        var legacy = new Menu
        {
            MenuId = legacyId, ParentId = 0, SystemCode = "", MenuName = "历史菜单-空SystemCode",
            MenuType = "C", Path = "legacy-empty-code", OrderNum = 99, Status = 1, Visible = true,
        };
        db.Menus.Add(legacy);
        db.SaveChanges();
        try
        {
            var scope = new OctopusUMC.Api.Services.MenuScopeService(db);
            var visible = await scope.ResolveAsync("umc", userId: 0, isAdmin: true);
            visible.Should().Contain(m => m.MenuId == legacyId);

            // 其它系统不能因为空串而误看到 UMC 历史菜单
            var wms = await scope.ResolveAsync("wms", userId: 0, isAdmin: true);
            wms.Should().NotContain(m => m.MenuId == legacyId);
        }
        finally
        {
            db.Menus.Remove(db.Menus.Find(legacyId)!);
            db.SaveChanges();
        }
    }

    [Fact]
    public async Task BindMenu_CrossSystemMenuIds_AreRejected()
    {
        using var db = NewDb();
        var editor = db.Roles.First(r => r.RoleKey == "editor");
        var umcUserMenu = db.Menus.First(m => m.SystemCode == "umc" && m.Permission == "system:user:list");

        // 清掉种子里已有的授权
        var existing = db.RoleMenus.Where(rm => rm.RoleId == editor.RoleId).ToList();
        db.RoleMenus.RemoveRange(existing);
        db.SaveChanges();

        // 声明替换 wms，却提交 umc 的菜单 ID
        var resp = await _client.PostAsJsonAsync("/api/system/role/menu", new
        {
            RoleId = editor.RoleId,
            SystemCode = "wms",
            MenuIds = new[] { umcUserMenu.MenuId },
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        using var verify = NewDb();
        verify.RoleMenus.Any(rm => rm.RoleId == editor.RoleId && rm.MenuId == umcUserMenu.MenuId)
            .Should().BeFalse("跨系统提交的菜单 ID 必须被忽略");
    }
}
