namespace OctopusOMS.Api.Services;

/// <summary>
/// 未付款锁库过期后台任务：复用 FR-06 的轮询 + 独立 scope 模式，
/// 每轮按 ExpiresAt 扫描并自动取消订单、释放锁库；配置 Inventory:LockExpiryWorkerEnabled 可关闭。
/// </summary>
public sealed class OrderLockExpiryWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration config,
    ILogger<OrderLockExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Inventory:LockExpiryWorkerEnabled", true)) return;
        var seconds = Math.Clamp(config.GetValue("Inventory:LockExpiryPollSeconds", 30), 5, 300);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var released = await scope.ServiceProvider
                    .GetRequiredService<OrderLockService>().ExpireOverdueAsync();
                if (released > 0)
                    logger.LogInformation("[oms-lock] 未付款超时自动释放 {Count} 条锁库凭证", released);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                logger.LogError(ex, "OMS 未付款锁库过期任务执行失败");
            }
            await Task.Delay(TimeSpan.FromSeconds(seconds), stoppingToken);
        }
    }
}
