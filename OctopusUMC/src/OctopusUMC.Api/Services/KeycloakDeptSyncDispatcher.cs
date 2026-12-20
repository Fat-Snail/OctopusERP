using Microsoft.EntityFrameworkCore;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Services;

/// <summary>
/// 部门 → Keycloak Groups 的同步调度器（单例，独立作用域）。
///
/// 背景（M2 欠债）：<c>docs/architecture/MINIAPP-PLATFORM.md</c> 写明「Groups 由 UMC 同步」，
/// 但 <see cref="KeycloakGroupService"/> 此前只被零售域调用，UMC 侧新增/删除部门
/// 从不刷新 Keycloak 组织组，用户的 <c>/depts/*</c> 成员关系也一直为空 ——
/// 依赖 groups claim 做组织维度鉴权的应用拿不到任何 ERP 组织信息。
///
/// 组路径约定：<c>/depts/d{DeptId}</c>。刻意用 ID 而不是部门名：
/// 部门改名在 ERP 里很常见，用名字作路径会留下孤儿组并让已下发的 token 失效；
/// 展示名仍由 UMC/OA 提供，token 里只需要稳定的标识。
///
/// 与 <see cref="KeycloakUserSyncDispatcher"/> 同样的作用域纪律：只持有
/// <see cref="IServiceScopeFactory"/>，每次同步自建作用域，失败只记日志不阻塞主流程。
/// </summary>
public class KeycloakDeptSyncDispatcher(
    IServiceScopeFactory scopeFactory,
    ILogger<KeycloakDeptSyncDispatcher> logger)
{
    /// <summary>ERP 组织组的受管前缀（零售业务组在 /tenants 下，互不干扰）</summary>
    public const string ManagedPrefix = "/depts";

    public static string GroupPathFor(long deptId) => $"{ManagedPrefix}/d{deptId}";

    /// <summary>部门新建/改名后确保组存在</summary>
    public async Task SyncDeptAsync(long deptId, CancellationToken ct = default)
    {
        await RunAsync("确保部门组存在", deptId, async groups =>
        {
            await groups.EnsureGroupAsync(GroupPathFor(deptId), ct);
            return true;
        });
    }

    /// <summary>部门删除后移除组（先清成员关系再删组，避免残留引用）</summary>
    public async Task DeleteDeptAsync(long deptId, CancellationToken ct = default)
    {
        await RunAsync("删除部门组", deptId, async groups =>
        {
            var path = GroupPathFor(deptId);
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            // 该部门下的成员逐个移出，再删组；用户可能很多，逐个处理即可（删除部门是低频操作）
            var userIds = await db.UserDepts.Where(ud => ud.DeptId == deptId)
                .Select(ud => ud.UserId).Distinct().ToListAsync(ct);
            foreach (var userId in userIds)
            {
                var userName = await db.Users.Where(u => u.UserId == userId)
                    .Select(u => u.UserName).FirstOrDefaultAsync(ct);
                if (userName is not null) await groups.RemoveUserFromGroupAsync(userName, path, ct);
            }
            return await groups.DeleteGroupAsync(path, ct);
        });
    }

    /// <summary>
    /// 按 UMC 的任职记录 reconcile 某个用户的 <c>/depts/*</c> 成员关系。
    /// 只动受管前缀内的组，零售业务组（/tenants/*）不受影响。
    /// </summary>
    public async Task SyncUserDeptsAsync(long userId, CancellationToken ct = default)
    {
        await RunAsync("同步用户部门组", userId, async groups =>
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var userName = await db.Users.Where(u => u.UserId == userId)
                .Select(u => u.UserName).FirstOrDefaultAsync(ct);
            if (userName is null) return false;

            var deptIds = await db.UserDepts.Where(ud => ud.UserId == userId)
                .Select(ud => ud.DeptId).Distinct().ToListAsync(ct);
            var desired = deptIds.Select(GroupPathFor).ToList();

            var result = await groups.SyncUserGroupsAsync(userName, ManagedPrefix, desired, ct);
            if (!result.Success)
                logger.LogWarning("用户部门组同步失败 UserName={UserName} Error={Error}", userName, result.Error);
            return result.Success;
        });
    }

    private async Task RunAsync(string what, long id, Func<KeycloakGroupService, Task<bool>> action)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var groups = scope.ServiceProvider.GetRequiredService<KeycloakGroupService>();
            if (!groups.Enabled) return;   // 开关关闭：静默跳过，与用户同步一致
            await action(groups);
        }
        catch (Exception ex)
        {
            // 组织组同步是最终一致性补充，不能因为它失败而让 UMC 的写操作回滚或报错
            logger.LogError(ex, "Keycloak {What} 失败 Id={Id}", what, id);
        }
    }
}
