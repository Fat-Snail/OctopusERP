using System.Collections.Concurrent;

namespace OctopusCommon.Services;

/// <summary>
/// UMC 下发的菜单短时缓存。按「系统 + 用户」隔离，5 分钟内复用；
/// UMC 拉取失败不写缓存（返回 null），下次请求会重新尝试，避免长期卡在降级态。
/// </summary>
public sealed class UmcMenuCache
{
    private readonly ConcurrentDictionary<(string System, long UserId), Entry> _entries = new();

    public List<UmcMenuNode>? Get(string system, long userId)
    {
        if (!_entries.TryGetValue((system, userId), out var entry)) return null;
        if (entry.ExpiresAt > DateTimeOffset.UtcNow) return entry.Menus;
        _entries.TryRemove((system, userId), out _);
        return null;
    }

    public void Set(string system, long userId, List<UmcMenuNode> menus, TimeSpan ttl) =>
        _entries[(system, userId)] = new Entry(menus, DateTimeOffset.UtcNow.Add(ttl));

    private sealed record Entry(List<UmcMenuNode> Menus, DateTimeOffset ExpiresAt);
}
