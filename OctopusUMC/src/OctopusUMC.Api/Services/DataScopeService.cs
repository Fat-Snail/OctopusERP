using Microsoft.EntityFrameworkCore;
using OctopusUMC.Infrastructure.Persistence;
using System.Security.Claims;

namespace OctopusUMC.Api.Services;

/// <summary>
/// 数据权限解析结果。
/// Scope: 1=全部 2=本部门及子部门 3=本部门 4=仅本人 5=自定义部门
/// </summary>
public sealed record DataScopeResult(bool All, HashSet<long> DeptIds, long UserId, int Scope)
{
    public bool OnlySelf => Scope == 4;
}

/// <summary>
/// 数据权限（行级）解析器。
///
/// Role.DataScope 字段一直存在但从未被任何查询使用——结果是「角色只能看本部门」
/// 这类约束完全没有生效。本服务把它翻译成可用的过滤条件：多角色取**最宽**（最小档位），
/// admin 等于「全部」，无角色的兜底为「仅本人」（fail-closed）。
/// </summary>
public class DataScopeService(ApplicationDbContext db)
{
    public async Task<DataScopeResult> ResolveAsync(ClaimsPrincipal principal, CancellationToken ct = default)
    {
        var userId = long.Parse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "0");

        var roleIds = await db.UserRoles
            .Where(x => x.UserId == userId)
            .Select(x => x.RoleId).Distinct().ToListAsync(ct);

        var roles = await db.Roles.Where(r => roleIds.Contains(r.RoleId)).ToListAsync(ct);

        // 无角色 → 什么都看不到（而不是看到全部）
        if (roles.Count == 0) return new DataScopeResult(false, new HashSet<long>(), userId, 4);

        if (roles.Any(r => r.RoleKey == "admin")) return new DataScopeResult(true, new HashSet<long>(), userId, 1);

        // 多角色取最宽（档位数字越小范围越大）
        var scope = roles.Select(r => int.TryParse(r.DataScope, out var v) ? v : 4).Min();

        var myDeptIds = await db.UserDepts
            .Where(ud => ud.UserId == userId)
            .Select(ud => ud.DeptId).Distinct().ToListAsync(ct);

        switch (scope)
        {
            case 1:
                return new DataScopeResult(true, new HashSet<long>(), userId, 1);

            case 2:
                return new DataScopeResult(false, await ExpandWithChildrenAsync(myDeptIds, ct), userId, 2);

            case 3:
                return new DataScopeResult(false, myDeptIds.ToHashSet(), userId, 3);

            case 5:
            {
                var custom = await db.RoleDepts
                    .Where(rd => roleIds.Contains(rd.RoleId))
                    .Select(rd => rd.DeptId).Distinct().ToListAsync(ct);
                return new DataScopeResult(false, custom.ToHashSet(), userId, 5);
            }

            default:
                // 仅本人：用户维度只返回自己（OnlySelf），但部门树仍需能看到自己所属部门
                return new DataScopeResult(false, myDeptIds.ToHashSet(), userId, 4);
        }
    }

    /// <summary>目标用户是否在当前数据权限范围内。</summary>
    public async Task<bool> CanAccessUserAsync(long targetUserId, ClaimsPrincipal principal, CancellationToken ct = default)
        => await CanAccessUserAsync(targetUserId, await ResolveAsync(principal, ct), ct);

    /// <summary>批量场景复用已解析的 scope，避免重复查询。</summary>
    public async Task<bool> CanAccessUserAsync(long targetUserId, DataScopeResult scope, CancellationToken ct = default)
    {
        if (scope.All) return true;
        if (scope.OnlySelf) return scope.UserId == targetUserId;
        return await db.UserDepts
            .AnyAsync(ud => ud.UserId == targetUserId && scope.DeptIds.Contains(ud.DeptId), ct);
    }

    /// <summary>
    /// 目标部门是否在当前数据权限范围内（严格判定，不含为保持树形而保留的祖先）。
    /// </summary>
    public async Task<bool> CanAccessDeptAsync(long deptId, ClaimsPrincipal principal, CancellationToken ct = default)
    {
        var scope = await ResolveAsync(principal, ct);
        return scope.All || scope.DeptIds.Contains(deptId);
    }

    /// <summary>当前可见的用户 ID 集合；null 表示不受限（admin）。</summary>
    public async Task<HashSet<long>?> GetScopedUserIdsAsync(ClaimsPrincipal principal, CancellationToken ct = default)
    {
        var scope = await ResolveAsync(principal, ct);
        if (scope.All) return null;
        if (scope.OnlySelf) return new HashSet<long> { scope.UserId };
        var ids = await db.UserDepts
            .Where(ud => scope.DeptIds.Contains(ud.DeptId))
            .Select(ud => ud.UserId)
            .Distinct()
            .ToListAsync(ct);
        return ids.ToHashSet();
    }

    /// <summary>非 admin 角色不得授予 admin 角色，防止通过修改用户提权。</summary>
    public async Task<bool> CanAssignRolesAsync(IEnumerable<long> roleIds, ClaimsPrincipal principal, CancellationToken ct = default)
    {
        var list = roleIds?.Distinct().ToList() ?? new List<long>();
        if (list.Count == 0) return true;
        var scope = await ResolveAsync(principal, ct);
        if (scope.All) return true;
        return !await db.Roles.AnyAsync(r => list.Contains(r.RoleId) && r.RoleKey == "admin", ct);
    }

    /// <summary>把给定部门集合按父子关系向下展开（含自身）。</summary>
    private async Task<HashSet<long>> ExpandWithChildrenAsync(List<long> roots, CancellationToken ct)

    {
        var all = await db.Depts.Select(d => new { d.DeptId, d.ParentId }).ToListAsync(ct);
        var childrenOf = all.GroupBy(d => d.ParentId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.DeptId).ToList());

        var result = new HashSet<long>();
        var queue = new Queue<long>(roots);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (!result.Add(id)) continue;
            if (childrenOf.TryGetValue(id, out var kids))
                foreach (var k in kids) queue.Enqueue(k);
        }
        return result;
    }
}