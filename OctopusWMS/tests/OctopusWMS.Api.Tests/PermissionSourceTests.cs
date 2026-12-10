using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Services;
using System.Security.Claims;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// MENU_UPGRADE_PLAN P3 — 权限来源开关（local / umc / union）。
///
/// 设计底线：默认 local 时行为与 P2 完全一致，任何灰度切换都不影响
/// 已登录用户的现有权限；admin 恒通配，不因切换来源失权。
/// </summary>
public class PermissionSourceTests
{
    private const string ClaimOnlyPerm = "wms:custom-from-umc";

    private static WmsPermissionService CreateService(string? source, params string[] roles)
    {
        var settings = new Dictionary<string, string?>();
        if (source is not null) settings[SystemPermissionServiceAlias.ConfigKey] = source;
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var sp = new ServiceCollection().AddSingleton<IConfiguration>(config).BuildServiceProvider();

        var claims = new List<Claim> { new("sub", "2") };
        foreach (var role in roles) claims.Add(new Claim("role", role));
        claims.Add(new Claim("permission", ClaimOnlyPerm));

        var ctx = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")),
            RequestServices = sp,
        };
        return new WmsPermissionService(new HttpContextAccessor { HttpContext = ctx });
    }

    // 避免测试项目也必须引用 OctopusCommon 命名空间别名；用常量转发
    private static class SystemPermissionServiceAlias
    {
        public const string ConfigKey = "Octopus:PermissionSource";
    }

    [Fact]
    public async Task DefaultLocal_IgnoresClaimPermissions()
    {
        var svc = CreateService(null, "editor");
        var perms = await svc.GetPermissionsAsync();

        perms.Should().Contain(WmsPermissions.OutboundManage, "本地映射在 local 模式下仍生效");
        perms.Should().NotContain(ClaimOnlyPerm, "默认 local：UMC claim 不参与判定");
    }

    [Fact]
    public async Task Union_MergesLocalAndClaimPermissions()
    {
        var svc = CreateService("union", "editor");
        var perms = await svc.GetPermissionsAsync();

        perms.Should().Contain(WmsPermissions.OutboundManage, "union 保留本地映射");
        perms.Should().Contain(ClaimOnlyPerm, "union 并入 UMC claim");
    }

    [Fact]
    public async Task Umc_UsesOnlyClaimPermissions()
    {
        var svc = CreateService("umc", "editor");
        var perms = await svc.GetPermissionsAsync();

        perms.Should().Contain(ClaimOnlyPerm);
        perms.Should().NotContain(WmsPermissions.OutboundManage,
            "umc 模式不并本地映射，editor 的作业权限必须来自 UMC 授权迁移");
    }

    [Fact]
    public async Task Umc_Admin_StillGetsWildcard()
    {
        var svc = CreateService("umc", "admin");
        var perms = await svc.GetPermissionsAsync();

        perms.Should().BeEquivalentTo(new[] { "*" }, "admin 恒通配，不需要枚举 claim 里的具体码");
    }

    [Fact]
    public async Task UnknownSource_FallsBackToLocal()
    {
        var svc = CreateService("typo-value", "editor");
        var perms = await svc.GetPermissionsAsync();

        perms.Should().Contain(WmsPermissions.OutboundManage);
        perms.Should().NotContain(ClaimOnlyPerm, "拼错的配置不应意外放行 claim 权限");
    }

    [Fact]
    public async Task Union_WithGlobalWildcard_GrantsLocalWildcard()
    {
        var settings = new Dictionary<string, string?> { ["Octopus:PermissionSource"] = "union" };
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var sp = new ServiceCollection().AddSingleton<IConfiguration>(config).BuildServiceProvider();
        var ctx = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("sub", "2"), new Claim("role", "common"), new Claim("permission", "*:*:*")], "test")),
            RequestServices = sp,
        };
        var svc = new WmsPermissionService(new HttpContextAccessor { HttpContext = ctx });

        var perms = await svc.GetPermissionsAsync();
        perms.Should().Contain("*", "UMC 的 *:*:* 应被识别为通配");
    }
}
