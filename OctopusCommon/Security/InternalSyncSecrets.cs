using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace OctopusCommon.Security;

/// <summary>
/// 内部同步 / 推送接口的 HMAC 密钥解析与验签（**fail-closed**）。
///
/// 背景：此前各系统内部端点普遍写成
///
///     var secret = config["UserSync:SharedSecret"];
///     if (!string.IsNullOrEmpty(secret)) { ...验签... }
///     // ← 密钥没配时直接落到业务逻辑
///
/// 也就是「配置缺失 = 不验签」。开发环境无感，生产一旦漏配，
/// 就等于把「可写用户主数据 / 公告 / 部门」的接口公开暴露。
///
/// 策略与 <see cref="InternalApiSecret"/> 一致：
/// - 显式配置 → 用它；
/// - 未配置且 Development / Test → 回退到公开在仓库里的开发密钥（保证本地与测试可用）；
/// - 其它环境未配置 → 返回 null，调用方必须**拒绝**（503），不能放行。
///
/// 注意：开发回退值必须与推送方（UMC 等）配置的值一致，否则本地联调会 401。
/// </summary>
public static class InternalSyncSecrets
{
    /// <summary>UMC → 各子系统用户/部门/公告同步所用的配置键</summary>
    public const string UserSyncConfigKey = "UserSync:SharedSecret";

    /// <summary>与 UMC / 各子系统 appsettings 中既有的开发密钥保持一致</summary>
    public const string UserSyncDevelopmentDefault = "octopus-sync-secret-key-2026";

    /// <summary>外部系统推送到本系统内部通知接口的配置键</summary>
    public const string NotifyConfigKey = "InternalNotify:SharedSecret";

    /// <summary>OA 内部通知接口的开发回退密钥</summary>
    public const string NotifyDevelopmentDefault = "oa-internal-notify-secret-dev";

    /// <summary>
    /// 解析验签密钥。返回 null 表示「未配置且非开发环境」，调用方必须拒绝请求。
    /// </summary>
    public static string? Resolve(
        IConfiguration config,
        IHostEnvironment env,
        string configKey = UserSyncConfigKey,
        string developmentDefault = UserSyncDevelopmentDefault)
    {
        var configured = config[configKey];
        if (!string.IsNullOrWhiteSpace(configured)) return configured;

        return env.IsDevelopment() || env.IsEnvironment("Test")
            ? developmentDefault
            : null;
    }

    /// <summary>计算签名头值（推送方与测试共用，避免两处手写漂移）。</summary>
    public static string Sign(string rawBody, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return "sha256=" + Convert.ToHexString(
            hmac.ComputeHash(Encoding.UTF8.GetBytes(rawBody))).ToLowerInvariant();
    }

    /// <summary>
    /// 校验 <c>X-Sync-Signature</c> 形态的签名头。
    /// 缺失 / 格式错 / 不匹配都返回 false（调用方统一 401）。
    /// </summary>
    public static bool Matches(string rawBody, string? signatureHeader, string secret)
    {
        if (string.IsNullOrEmpty(signatureHeader) || !signatureHeader.StartsWith("sha256="))
            return false;

        var provided = signatureHeader["sha256=".Length..];
        var expected = Sign(rawBody, secret)["sha256=".Length..];

        // 定长比较，避免按字符早退的时间差异
        var a = Encoding.UTF8.GetBytes(provided);
        var b = Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}
