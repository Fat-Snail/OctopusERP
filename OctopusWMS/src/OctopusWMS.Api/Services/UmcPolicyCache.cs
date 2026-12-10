using System.Collections.Concurrent;
using OctopusCommon.Services;

namespace OctopusWMS.Api.Services;

/// <summary>
/// UMC 权限策略的短时缓存：列表页每次都回源 UMC 会放大延迟，
/// 5 分钟内复用同一份策略；失败不缓存，下次请求会重新尝试。
/// </summary>
public sealed class UmcPolicyCache
{
    private readonly ConcurrentDictionary<long, Entry> _entries = new();

    public UmcEffectivePolicy? Get(long userId)
    {
        if (!_entries.TryGetValue(userId, out var entry)) return null;
        if (entry.ExpiresAt > DateTimeOffset.UtcNow) return entry.Policy;
        _entries.TryRemove(userId, out _);
        return null;
    }

    public void Set(long userId, UmcEffectivePolicy policy, TimeSpan ttl) =>
        _entries[userId] = new Entry(policy, DateTimeOffset.UtcNow.Add(ttl));

    private sealed record Entry(UmcEffectivePolicy Policy, DateTimeOffset ExpiresAt);
}
