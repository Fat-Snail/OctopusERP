using Microsoft.Extensions.Caching.Distributed;

namespace OctopusUMC.Api.Services;

/// <summary>
/// 菜单/权限相关缓存的统一失效器。
///
/// 背景：`umc:menu:tree` 是全量菜单树（管理端用）；新增的 `umc:menu:routes:*` 是
/// 「按角色过滤后的可见菜单」（侧边栏用）。后者按用户缓存，逐用户清理不现实，
/// 因此用一个版本号（`umc:menu:routes:ver`）做整体失效：角色/菜单/用户角色一变就 +1，
/// 旧版本 key 自然不再命中。
/// </summary>
public class MenuCacheInvalidator(IDistributedCache cache)
{
    public const string TreeKey = "umc:menu:tree";
    private const string VersionKey = "umc:menu:routes:ver";

    private static readonly DistributedCacheEntryOptions VersionOpt = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(7),
    };

    /// <summary>菜单/角色授权变化后调用：清全量树缓存并推进 routes 版本号。</summary>
    public void Invalidate()
    {
        cache.Remove(TreeKey);
        var raw = cache.GetString(VersionKey);
        var next = (int.TryParse(raw, out var v) ? v : 0) + 1;
        cache.SetString(VersionKey, next.ToString(), VersionOpt);
    }

    /// <summary>当前 routes 版本，用于构造缓存 key。</summary>
    public string CurrentVersion() => cache.GetString(VersionKey) ?? "0";
}