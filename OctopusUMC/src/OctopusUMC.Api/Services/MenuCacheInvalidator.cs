using Microsoft.Extensions.Caching.Distributed;

namespace OctopusUMC.Api.Services;

/// <summary>
/// 菜单/权限相关缓存的统一失效器。
///
/// 背景：`umc:menu:tree` 是全量菜单树（管理端用）；新增的 `umc:menu:routes:*` 是
/// 「按角色过滤后的可见菜单」（侧边栏用）。后者按用户缓存，逐用户清理不现实，
/// 因此用一个版本号（`umc:menu:routes:ver`）做整体失效：角色/菜单/用户角色一变就 +1，
/// 旧版本 key 自然不再命中。
///
/// 容错约定：缓存失效是非关键路径，任何缓存后端故障（Redis 未启动、证书/TLS 不匹配、
/// 认证失败、网络抖动）都不得向外抛出。特别是启动阶段 Program.cs 会无条件调用
/// Invalidate()，如果它抛异常会直接打崩整个 UMC 进程（表现为服务端口无响应、登录失败）。
/// </summary>
public class MenuCacheInvalidator(
    IDistributedCache cache,
    ILogger<MenuCacheInvalidator> logger)
{
    public const string TreeKey = "umc:menu:tree";
    private const string VersionKey = "umc:menu:routes:ver";

    // 缓存后端不可用时的进程内版本号。Invalidator 注册为 Scoped，实例无法保留状态，
    // 故用 static + Interlocked，保证降级期间同一进程内版本号仍能单调推进。
    private static int _degradedVersion;
    // 降级日志节流：首次 warning 带完整异常，后续降为 debug，避免 Redis 长时间不可用时刷屏。
    private static int _degradedWarned;

    private static readonly DistributedCacheEntryOptions VersionOpt = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(7),
    };

    /// <summary>菜单/角色授权变化后调用：清全量树缓存并推进 routes 版本号。</summary>
    public void Invalidate()
    {
        try
        {
            cache.Remove(TreeKey);
            var raw = cache.GetString(VersionKey);
            var next = (int.TryParse(raw, out var v) ? v : 0) + 1;
            cache.SetString(VersionKey, next.ToString(), VersionOpt);
        }
        catch (Exception ex)
        {
            LogDegraded(ex, "失效菜单缓存");
            Interlocked.Increment(ref _degradedVersion);
        }
    }

    /// <summary>当前 routes 版本，用于构造缓存 key。缓存不可用时回退到进程内版本号。</summary>
    public string CurrentVersion()
    {
        try
        {
            return cache.GetString(VersionKey) ?? "0";
        }
        catch (Exception ex)
        {
            LogDegraded(ex, "读取菜单路由版本");
            return Volatile.Read(ref _degradedVersion).ToString();
        }
    }

    private void LogDegraded(Exception ex, string operation)
    {
        if (Interlocked.Exchange(ref _degradedWarned, 1) == 0)
            logger.LogWarning(ex,
                "[menu-cache] {Operation}失败（缓存后端不可用，如 Redis 未启动 / TLS 证书不匹配 / 认证失败），已降级为进程内版本号；后续同类降级将降为 Debug，不再重复输出堆栈",
                operation);
        else
            logger.LogDebug(ex, "[menu-cache] {Operation}失败，已降级", operation);
    }
}
