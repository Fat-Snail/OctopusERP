using Microsoft.EntityFrameworkCore;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Services;

/// <summary>
/// 按用户与系统解析可见菜单树。
///
/// 抽成共享服务是为了让浏览器端点（my-routes）与内部端点（internal/menus/my-menus）
/// 走完全相同的裁剪逻辑——否则会出现「UMC 界面看得见、业务系统却拿不到」的漂移。
///
/// 规则与历史实现一致：
/// - admin 全量；其它用户按 RoleMenu 授权；
/// - 自动补全父目录，避免子页面挂在不可见父节点上；
/// - 剪掉没有可见子页面的空目录。
/// </summary>
public sealed class MenuScopeService(ApplicationDbContext db)
{
    public static readonly string[] KnownSystems =
    ["umc", "wms", "mes", "oms", "plm", "fin", "crm", "hrm", "oa"];

    public static string Normalize(string? system) =>
        !string.IsNullOrWhiteSpace(system) && KnownSystems.Contains(system.Trim().ToLowerInvariant())
            ? system.Trim().ToLowerInvariant()
            : "umc";

    /// <summary>返回指定用户在该系统可见的菜单（M + C，不含 F 按钮）。</summary>
    public async Task<List<Menu>> ResolveAsync(
        string systemCode, long userId, bool isAdmin, CancellationToken ct = default)
    {
        // 空 SystemCode 是 P0 之前的旧 UMC 菜单（新增列时回填成 ''），
        // 仍按 umc 处理，避免升级后历史库侧边栏全空。
        var isUmc = systemCode == "umc";
        var pages = await db.Menus.AsNoTracking()
            .Where(m => m.Status == 1 && m.Visible && m.MenuType != "F"
                && (m.SystemCode == systemCode || (isUmc && (m.SystemCode == null || m.SystemCode == ""))))
            .OrderBy(m => m.OrderNum)
            .ToListAsync(ct);

        if (!isAdmin)
        {
            var roleIds = await db.UserRoles.AsNoTracking()
                .Where(ur => ur.UserId == userId)
                .Select(ur => ur.RoleId).Distinct().ToListAsync(ct);
            var grantedIds = await db.RoleMenus.AsNoTracking()
                .Where(rm => roleIds.Contains(rm.RoleId))
                .Select(rm => rm.MenuId).Distinct().ToHashSetAsync(ct);

            var byId = pages.ToDictionary(m => m.MenuId);
            var keep = pages.Where(m => grantedIds.Contains(m.MenuId))
                .Select(m => m.MenuId).ToHashSet();

            foreach (var id in keep.ToList())
            {
                var parentId = byId[id].ParentId;
                while (parentId != 0 && byId.TryGetValue(parentId, out var pm) && keep.Add(parentId))
                    parentId = pm.ParentId;
            }

            pages = pages.Where(m => keep.Contains(m.MenuId)).ToList();
        }

        return PruneEmptyDirectories(pages);
    }

    /// <summary>剪掉没有可见 C 页面后代的 M 目录，避免业务系统侧边栏出现空分组。</summary>
    private static List<Menu> PruneEmptyDirectories(List<Menu> pages)
    {
        var byId = pages.ToDictionary(m => m.MenuId);
        var hasPage = new HashSet<long>();

        foreach (var page in pages.Where(m => m.MenuType == "C"))
        {
            hasPage.Add(page.MenuId);
            var parentId = page.ParentId;
            while (parentId != 0 && byId.TryGetValue(parentId, out var parent))
            {
                hasPage.Add(parentId);
                parentId = parent.ParentId;
            }
        }

        return pages.Where(m => m.MenuType != "M" || hasPage.Contains(m.MenuId)).ToList();
    }
}
