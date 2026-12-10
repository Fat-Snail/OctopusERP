using Microsoft.EntityFrameworkCore;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Services;

/// <summary>
/// 解析用户的有效权限码（UMC 侧唯一事实源）。
///
/// 供三处复用，避免「登录 Cookie 有一套、OIDC token 又一套」的漂移：
/// - AccountController.Login / Refresh：写入 Cookie claim + LoginResponse
/// - AuthorizationController.Authorize：写入 OIDC access_token 的 permission claim
///
/// 规则（与 HasPermissionAttribute / 各子系统 SensitiveFieldPolicy 对齐）：
/// - admin → 通配 *:*:*（一条即可，不必枚举所有菜单）
/// - 其它角色 → RoleMenu 授权的菜单中，C（页面）与 F（按钮）携带的 Permission 并集
/// - 目录（M）不携带权限串，忽略
/// </summary>
public static class UserPermissionResolver
{
    public const string AdminWildcard = "*:*:*";

    /// <summary>同步版（登录/授权端点用，与现有查询保持一致）。</summary>
    public static List<string> Resolve(ApplicationDbContext db, long userId)
    {
        var roleIds = db.UserRoles.Where(ur => ur.UserId == userId).Select(ur => ur.RoleId).ToList();
        var isAdmin = db.Roles.Any(r => roleIds.Contains(r.RoleId) && r.RoleKey == "admin");
        if (isAdmin) return [AdminWildcard];

        var menuIds = db.RoleMenus.Where(rm => roleIds.Contains(rm.RoleId))
            .Select(rm => rm.MenuId).Distinct().ToList();
        return db.Menus
            .Where(m => menuIds.Contains(m.MenuId) && m.MenuType != "M"
                        && m.Permission != null && m.Permission != "")
            .Select(m => m.Permission!).Distinct().ToList();
    }

    /// <summary>异步版（刷新端点用）。</summary>
    public static async Task<List<string>> ResolveAsync(ApplicationDbContext db, long userId, CancellationToken ct = default)
    {
        var roleIds = await db.UserRoles.Where(ur => ur.UserId == userId)
            .Select(ur => ur.RoleId).ToListAsync(ct);
        var isAdmin = await db.Roles.AnyAsync(r => roleIds.Contains(r.RoleId) && r.RoleKey == "admin", ct);
        if (isAdmin) return [AdminWildcard];

        var menuIds = await db.RoleMenus.Where(rm => roleIds.Contains(rm.RoleId))
            .Select(rm => rm.MenuId).Distinct().ToListAsync(ct);
        return await db.Menus
            .Where(m => menuIds.Contains(m.MenuId) && m.MenuType != "M"
                        && m.Permission != null && m.Permission != "")
            .Select(m => m.Permission!).Distinct().ToListAsync(ct);
    }
}
