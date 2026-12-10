using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// MENU_UPGRADE_PLAN P3 — 业务权限迁移脚本回归。
///
/// 验证 20261210_001 能把 editor 现有的 PlatformRoleMap 权限快照
/// 授权到 UMC RoleMenu，且用 RoleKey + Permission 匹配（不依赖动态 MenuId），
/// 重复执行幂等、不误伤其它角色。
/// </summary>
public class BusinessPermissionMigrationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public BusinessPermissionMigrationTests(TestWebApplicationFactory factory) => _factory = factory;

    private ApplicationDbContext NewDb()
    {
        var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    }

    [Fact]
    public void Migration_GrantsEditorBusinessPermissions()
    {
        using var db = NewDb();
        // 显式应用迁移（测试工厂默认只跑 Seeder）；throwOnError=true 暴露 SQL 方言/表名错误
        DataMigrationRunner.Apply(db, throwOnError: true);

        var editor = db.Roles.First(r => r.RoleKey == "editor");
        var grantedPerms = (from rm in db.RoleMenus.Where(rm => rm.RoleId == editor.RoleId)
                            join m in db.Menus on rm.MenuId equals m.MenuId
                            where m.Permission != null
                            select m.Permission!).ToHashSet();

        // 各系统 editor 现有映射的代表性权限码
        grantedPerms.Should().Contain("wms:inbound:manage");
        grantedPerms.Should().Contain("fin:voucher:post");
        grantedPerms.Should().Contain("mes:workorder:manage");
        grantedPerms.Should().Contain("oms:order:manage");
        grantedPerms.Should().Contain("crm:customer:manage");
        grantedPerms.Should().Contain("plm:product:manage");

        // 不应给予仅 admin 的权限
        grantedPerms.Should().NotContain("plm:vector:admin");
    }

    [Fact]
    public void Migration_IsIdempotent_AndDoesNotTouchOtherRoles()
    {
        using var db = NewDb();
        DataMigrationRunner.Apply(db, throwOnError: true);

        var editor = db.Roles.First(r => r.RoleKey == "editor");
        var before = db.RoleMenus.Count(rm => rm.RoleId == editor.RoleId);

        // 再次执行：runner 会按 sys_data_migration 跳过；即使强制执行，SQL 的 NOT EXISTS 也幂等
        DataMigrationRunner.Apply(db, throwOnError: true);
        var after = db.RoleMenus.Count(rm => rm.RoleId == editor.RoleId);
        after.Should().Be(before);

        // common 角色仍只有工作台，没有被业务权限误伤
        var common = db.Roles.First(r => r.RoleKey == "common");
        var commonBusiness = (from rm in db.RoleMenus.Where(rm => rm.RoleId == common.RoleId)
                              join m in db.Menus on rm.MenuId equals m.MenuId
                              where m.Permission != null && m.Permission.Contains(':')
                              select m.Permission!).ToList();
        commonBusiness.Should().NotContain(p => p.StartsWith("wms:") || p.StartsWith("fin:"));
    }
}
