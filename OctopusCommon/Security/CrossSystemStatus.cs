using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace OctopusCommon.Security;

/// <summary>单个跨系统链路的配置快照（只暴露目标名与是否配置，不泄露密钥）。</summary>
public sealed record CrossSystemLink(
    string Source,
    string Target,
    string ConfigKey,
    bool Configured,
    string? LastError = null,
    DateTimeOffset? LastCheckedAt = null);

/// <summary>
/// 跨系统链路状态登记处。
///
/// 背景：原先跨系统调用在地址未配置时一律静默 return 空结果，功能"看起来存在"却从未生效。
/// 本登记处让每个子系统在启动时显式登记自己依赖的链路：
/// - 配置缺失 → 启动日志 Warning（不再无声失败）；
/// - 运行时可通过 /health/cross-system 读取 configured / lastError / lastCheckedAt。
///
/// 线程安全：登记只发生在启动阶段，运行时只追加调用结果，用 lock 保护快照。
/// </summary>
public static class CrossSystemStatus
{
    private static readonly object Gate = new();
    private static readonly List<CrossSystemLink> Links = [];

    /// <summary>启动时登记链路。配置缺失时写 Warning，并返回 configured=false。</summary>
    public static bool Register(
        IConfiguration config,
        ILogger logger,
        string source,
        string target,
        string configKey,
        bool warnWhenMissing = true)
    {
        var value = config[configKey];
        var configured = !string.IsNullOrWhiteSpace(value);
        if (!configured && warnWhenMissing)
            logger.LogWarning(
                "[CrossSystem] {Source} → {Target} 链路未配置 ({ConfigKey})：相关聚合/推送将静默降级，请检查 appsettings",
                source, target, configKey);

        lock (Gate)
        {
            Links.RemoveAll(x => x.Source == source && x.Target == target);
            Links.Add(new CrossSystemLink(source, target, configKey, configured));
        }
        return configured;
    }

    /// <summary>运行时记录一次调用结果（成功传 null 错误）。</summary>
    public static void Record(string source, string target, string? error, DateTimeOffset at)
    {
        lock (Gate)
        {
            var idx = Links.FindIndex(x => x.Source == source && x.Target == target);
            if (idx < 0) return;
            var old = Links[idx];
            Links[idx] = old with { LastError = error, LastCheckedAt = at, Configured = true };
        }
    }

    /// <summary>返回只读快照，按 source + target 排序，便于诊断端点稳定输出。</summary>
    public static IReadOnlyList<CrossSystemLink> Snapshot(string? source = null)
    {
        lock (Gate)
        {
            return Links
                .Where(x => source is null || x.Source == source)
                .OrderBy(x => x.Source).ThenBy(x => x.Target)
                .Select(x => x with { })
                .ToList();
        }
    }
}
