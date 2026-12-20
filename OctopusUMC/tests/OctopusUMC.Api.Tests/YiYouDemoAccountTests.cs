using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusCommon.Seeding;
using OctopusUMC.Api.DTOs;
using OctopusUMC.Api.Services;
using OctopusUMC.Infrastructure.Persistence;
using System.Net.Http.Json;
using System.Security.Claims;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// 易尤演示账号回归（租户管理员 yiyi_admin + 李四业务员角色）。
///
/// 契约来源：DemoCompanyProfile（UserId/RoleId/RoleKey 单一真相源）。
/// 验证四件事：
/// 1. 账号真实存在且能用统一密码登录（不是只在契约里写着）；
/// 2. 租户管理员功能权限齐全（拿到业务权限码），但 RoleKey 非 admin（不拿 *:*:*）；
/// 3. 数据范围限定易尤集团部门树（500+），看不到章鱼科技(1)/海星科技(9)；
/// 4. 李四保留原角色且追加 yiyi_sales，种子可重复执行不产生重复数据。
/// </summary>
public class YiYouDemoAccountTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public YiYouDemoAccountTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task TenantAdmin_Exists_AndCanLoginWithUnifiedPassword()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var admin = await db.Users.SingleOrDefaultAsync(u => u.UserName == DemoCompanyProfile.YiYouAdminUserName);
        admin.Should().NotBeNull();
        admin!.NickName.Should().Be(DemoCompanyProfile.YiYouAdminDisplayName);
        admin.Status.Should().Be(1);
        BCrypt.Net.BCrypt.Verify(DemoCompanyProfile.DemoAccountPassword, admin.PasswordHash).Should().BeTrue();
        // 固定 UserId 应落地（未被占用时）；若被占用则回退自增，至少不能是 0
        admin.UserId.Should().BeGreaterThan(0);

        var resp = await _client.PostAsJsonAsync("/api/account/login", new
        {
            userName = DemoCompanyProfile.YiYouAdminUserName,
            password = DemoCompanyProfile.DemoAccountPassword,
        });
        var body = (await resp.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>())!;
        body.Code.Should().Be(200, body.Msg);
    }

    [Fact]
    public async Task TenantAdmin_HasFullPermissions_ButNotAdminWildcard()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var admin = await db.Users.SingleAsync(u => u.UserName == DemoCompanyProfile.YiYouAdminUserName);

        var perms = UserPermissionResolver.Resolve(db, admin.UserId);

        // 功能权限齐全：拿到 UMC 管理权限码 + 业务系统权限码
        perms.Should().Contain("system:user:list");
        perms.Should().Contain("fin:voucher:read");
        perms.Should().Contain("wms:inbound:manage");
        // 但不拿 admin 通配（否则 DataScopeService/Resolver 会当成全局超管）
        perms.Should().NotContain("*:*:*");

        var role = await db.Roles.SingleAsync(r => r.RoleKey == DemoCompanyProfile.YiYouAdminRoleKey);
        role.RoleKey.Should().NotBe("admin");
        role.DataScope.Should().Be("2"); // 本部门及子部门
    }

    [Fact]
    public async Task TenantAdmin_DataScope_IsLimitedToYiYouDeptTree()
    {
        using var scope = _factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<DataScopeService>();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, DemoCompanyProfile.YiYouAdminUserId.ToString()),
            new Claim(ClaimTypes.Role, DemoCompanyProfile.YiYouAdminRoleKey),
        }, "test"));

        var result = await svc.ResolveAsync(principal);
        result.All.Should().BeFalse("租户管理员不是全局超管");
        result.Scope.Should().Be(2);
        // 归属易尤集团根节点，展开后覆盖 500/501-507
        result.DeptIds.Should().Contain(DemoCompanyProfile.Departments.Select(d => d.Id));
        result.DeptIds.Should().NotContain(1, "章鱼科技(1) 不应可见");
        result.DeptIds.Should().NotContain(9, "海星科技(9) 不应可见");

        // 组织内用户可见，组织外用户（admin/zhangsan/lisi）不可见
        (await svc.CanAccessUserAsync(DemoCompanyProfile.YiYouAdminUserId, result)).Should().BeTrue();
        (await svc.CanAccessUserAsync(1, result)).Should().BeFalse();
        (await svc.CanAccessUserAsync(DemoCompanyProfile.SalesRepLiSiUserId, result)).Should().BeFalse();
    }

    [Fact]
    public async Task LiSi_KeepsExistingRoles_AndGainsSalesRole()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var roleIds = await db.UserRoles.Where(ur => ur.UserId == DemoCompanyProfile.SalesRepLiSiUserId)
            .Select(ur => ur.RoleId).ToListAsync();

        // 既有角色（common=2、editor=3）保留，既有测试语义不破
        roleIds.Should().Contain(2);
        roleIds.Should().Contain(3);
        var salesRole = await db.Roles.SingleAsync(r => r.RoleKey == DemoCompanyProfile.YiYouSalesRoleKey);
        roleIds.Should().Contain(salesRole.RoleId);
        salesRole.DataScope.Should().Be("4"); // 仅本人
    }

    [Fact]
    public async Task BuyerLiMei_And_McHuangJianwei_Exist_WithRoleDeptAndLogin()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        foreach (var (userName, displayName, roleKey) in new[]
        {
            (DemoCompanyProfile.BuyerLiMeiUserName, DemoCompanyProfile.BuyerLiMeiDisplayName, DemoCompanyProfile.YiYouBuyerRoleKey),
            (DemoCompanyProfile.McHuangJianweiUserName, DemoCompanyProfile.McHuangJianweiDisplayName, DemoCompanyProfile.YiYouMcRoleKey),
        })
        {
            var user = await db.Users.SingleOrDefaultAsync(u => u.UserName == userName);
            user.Should().NotBeNull($"YE-34 演示账号 {userName} 应已落地 UMC");
            user!.NickName.Should().Be(displayName);
            user.Status.Should().Be(1);
            BCrypt.Net.BCrypt.Verify(DemoCompanyProfile.DemoAccountPassword, user.PasswordHash).Should().BeTrue();

            // 归属易潮玩·供应链部(506)
            (await db.UserDepts.AnyAsync(ud => ud.UserId == user.UserId &&
                ud.DeptId == DemoCompanyProfile.SupplyChainDeptId && ud.IsPrimary))
                .Should().BeTrue($"演示账号 {userName} 应归属供应链部(506)");

            // 角色 yiyi_buyer / yiyi_mc，数据范围仅本人(4)
            var roleIds = await db.UserRoles.Where(ur => ur.UserId == user.UserId).Select(ur => ur.RoleId).ToListAsync();
            var role = await db.Roles.SingleAsync(r => r.RoleKey == roleKey);
            roleIds.Should().Contain(role.RoleId);
            role.DataScope.Should().Be("4");

            // 可用统一密码登录
            var resp = await _client.PostAsJsonAsync("/api/account/login", new
            {
                userName,
                password = DemoCompanyProfile.DemoAccountPassword,
            });
            var body = (await resp.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>())!;
            body.Code.Should().Be(200, body.Msg);
        }
    }

    [Fact]
    public async Task BuyerAndMc_Roles_AreGrantedMesMenusIncludingWorkbenches()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var mesMenuIds = await db.Menus.Where(m => m.SystemCode == "mes").Select(m => m.MenuId).ToListAsync();
        mesMenuIds.Should().NotBeEmpty();

        var expectedPaths = new[]
        {
            "/buyer-workbench", "/mc-workbench", "/rfq", "/tooling", "/iqc", "/supplier-scorecard",
        };
        var pathToId = await db.Menus.Where(m => expectedPaths.Contains(m.Path))
            .ToDictionaryAsync(m => m.Path, m => m.MenuId);
        pathToId.Keys.Should().Contain(expectedPaths, "6 个 YE-34 菜单应由 BusinessMenuSeeder 登记");

        foreach (var roleKey in new[] { DemoCompanyProfile.YiYouBuyerRoleKey, DemoCompanyProfile.YiYouMcRoleKey })
        {
            var role = await db.Roles.SingleAsync(r => r.RoleKey == roleKey);
            var granted = await db.RoleMenus.Where(rm => rm.RoleId == role.RoleId)
                .Select(rm => rm.MenuId).ToListAsync();
            granted.Should().Contain(1, "工作台入口 menuId=1");
            granted.Should().Contain(10, "个人中心 menuId=10");
            granted.Should().Contain(mesMenuIds, "应授全部 MES 菜单（含工作台/询价/采购/模具/IQC/绩效）");
            granted.Should().Contain(pathToId.Values, "应涵盖两个工作台与询价/模具/IQC/绩效页面");
        }
    }

    [Fact]
    public async Task Seed_IsIdempotent_NoDuplicateAccountsOrRoles()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // 再跑一次种子（模拟服务重启）
        DbSeeder.SeedYiYouAccounts(db);

        (await db.Users.CountAsync(u => u.UserName == DemoCompanyProfile.YiYouAdminUserName)).Should().Be(1);
        (await db.Roles.CountAsync(r => r.RoleKey == DemoCompanyProfile.YiYouAdminRoleKey)).Should().Be(1);
        (await db.Roles.CountAsync(r => r.RoleKey == DemoCompanyProfile.YiYouSalesRoleKey)).Should().Be(1);
        (await db.Users.CountAsync(u => u.UserName == DemoCompanyProfile.BuyerLiMeiUserName)).Should().Be(1);
        (await db.Users.CountAsync(u => u.UserName == DemoCompanyProfile.McHuangJianweiUserName)).Should().Be(1);
        (await db.Roles.CountAsync(r => r.RoleKey == DemoCompanyProfile.YiYouBuyerRoleKey)).Should().Be(1);
        (await db.Roles.CountAsync(r => r.RoleKey == DemoCompanyProfile.YiYouMcRoleKey)).Should().Be(1);
        var admin = await db.Users.SingleAsync(u => u.UserName == DemoCompanyProfile.YiYouAdminUserName);
        (await db.UserDepts.CountAsync(ud => ud.UserId == admin.UserId && ud.DeptId == 500)).Should().Be(1);
        (await db.UserRoles.CountAsync(ur => ur.UserId == admin.UserId &&
            ur.RoleId == DemoCompanyProfile.YiYouAdminRoleId)).Should().Be(1);
    }
}
