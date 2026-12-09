using Microsoft.EntityFrameworkCore;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Services;

/// <summary>
/// Keycloak 存量回填（用户 + 部门组织组 + 用户任职成员关系）。
///
/// 背景：<see cref="KeycloakSyncService"/> 与 <see cref="KeycloakDeptSyncDispatcher"/>
/// 都只在 UMC 数据被增删改时触发，所以「打开开关」并不会把**已经存在**的数据补到
/// Keycloak 里。实测过两次同样的坑：
/// - 用户侧：开关打开后 Keycloak 里仍只有 realm JSON 种进去的 admin/zhangsan，
///   lisi/wangwu/editor 等 10 个平台员工无法登录任何 OIDC 应用。
/// - 部门侧：<c>/depts/*</c> 组织组在有人改动部门之前根本不存在，依赖 groups claim
///   做组织维度鉴权的应用拿到的是空集合。
///
/// 本 worker 在启动后做一次全量 upsert（幂等，失败只记日志），
/// 让"打开同步开关"这一动作真正生效。
///
/// 顺序刻意是 **组 → 用户 → 成员关系**：成员关系指向的组必须先存在，
/// 否则 reconcile 会在一批「找不到组」的失败里空转。
/// </summary>
public class KeycloakBackfillWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<KeycloakBackfillWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // 让 AppHost/DB 先就绪，避免与启动迁移竞争
            await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            await BackfillAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 正常停机
        }
        catch (Exception ex)
        {
            // 回填失败不能拖垮 UMC 启动
            logger.LogError(ex, "Keycloak 存量回填失败");
        }
    }

    /// <summary>
    /// 回填主体。与启动延时解耦：既可被运维手动触发，也便于测试直接调用（不必等 3 秒）。
    /// </summary>
    public async Task BackfillAsync(CancellationToken ct = default)
    {
        using var scope = scopeFactory.CreateScope();
        var keycloak = scope.ServiceProvider.GetRequiredService<KeycloakSyncService>();

        if (!keycloak.Enabled)
        {
            logger.LogInformation("Keycloak 同步未启用（Keycloak:SyncEnabled=false），跳过存量回填");
            return;
        }

        var deptGroups = scope.ServiceProvider.GetRequiredService<KeycloakDeptSyncDispatcher>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var depts = await db.Depts.AsNoTracking().ToListAsync(ct);
        var users = await db.Users.AsNoTracking().ToListAsync(ct);
        if (depts.Count == 0 && users.Count == 0) return;

        logger.LogInformation("开始存量回填到 Keycloak：{Depts} 个部门 / {Users} 个用户",
            depts.Count, users.Count);

        // 1) 组织组先就位
        foreach (var dept in depts)
        {
            if (ct.IsCancellationRequested) break;
            await deptGroups.SyncDeptAsync(dept.DeptId, ct);
        }

        // 2) 用户本体
        foreach (var user in users)
        {
            if (ct.IsCancellationRequested) break;
            await keycloak.SyncUserAsync(user, ct);
        }

        // 3) 任职 → /depts/* 成员关系（组已存在，reconcile 才有意义）
        foreach (var user in users)
        {
            if (ct.IsCancellationRequested) break;
            await deptGroups.SyncUserDeptsAsync(user.UserId, ct);
        }

        logger.LogInformation("Keycloak 存量回填完成：{Depts} 个部门组 / {Users} 个用户",
            depts.Count, users.Count);
    }
}
