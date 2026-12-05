using OctopusUMC.Core.Domain.Entities;

namespace OctopusUMC.Api.Services;

/// <summary>
/// P9-补：在独立 DI 作用域内执行 Keycloak 用户同步的调度器（单例）。
///
/// 背景：<see cref="KeycloakSyncService"/> 依赖 scoped 的 ApplicationDbContext。
/// 控制器里若用 `_ = _keycloak.SyncUserAsync(user)` fire-and-forget，请求返回后
/// 请求作用域被释放，后台任务继续读已释放的 DbContext 会抛 ObjectDisposedException，
/// 且异常被内部 try/catch 吞掉 —— 表现为「UMC 成功、Keyclok 没同步」。
///
/// 本调度器只持有 IServiceScopeFactory 与 logger；每次同步都从根容器新建一个
/// 独立作用域，作用域生命周期由本次同步自身持有，与 HTTP 请求无关。
/// 方法返回 Task：生产代码 fire-and-forget 丢弃即可；测试可 await 以获得确定性。
/// </summary>
public class KeycloakUserSyncDispatcher(
    IServiceScopeFactory scopeFactory,
    ILogger<KeycloakUserSyncDispatcher> logger)
{
    /// <summary>同步用户（可附带初始/重置密码）</summary>
    public async Task SyncUserAsync(User user, string? password = null)
    {
        // 快照：只取标量字段，避免把已释放作用域的 EF 实体带进独立作用域
        var snapshot = new User
        {
            UserId = user.UserId,
            UserName = user.UserName,
            NickName = user.NickName,
            Email = user.Email,
            Status = user.Status,
        };

        using var scope = scopeFactory.CreateScope();
        var keycloak = scope.ServiceProvider.GetRequiredService<KeycloakSyncService>();
        if (!keycloak.Enabled) return;

        try
        {
            await keycloak.SyncUserAsync(snapshot);
            if (!string.IsNullOrEmpty(password))
                await keycloak.ResetPasswordAsync(snapshot.UserId, snapshot.UserName, password);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Keycloak 同步失败 UserId={UserId}", snapshot.UserId);
        }
    }

    /// <summary>删除 Keycloak 用户</summary>
    public async Task DeleteUserAsync(string userName)
    {
        using var scope = scopeFactory.CreateScope();
        var keycloak = scope.ServiceProvider.GetRequiredService<KeycloakSyncService>();
        if (!keycloak.Enabled) return;

        try
        {
            await keycloak.DeleteUserAsync(userName);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Keycloak 删除失败 UserName={UserName}", userName);
        }
    }

    /// <summary>重置 Keycloak 用户密码</summary>
    public async Task ResetPasswordAsync(long userId, string userName, string newPassword)
    {
        using var scope = scopeFactory.CreateScope();
        var keycloak = scope.ServiceProvider.GetRequiredService<KeycloakSyncService>();
        if (!keycloak.Enabled) return;

        try
        {
            await keycloak.ResetPasswordAsync(userId, userName, newPassword);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Keycloak 重置密码失败 UserId={UserId}", userId);
        }
    }
}