using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace OctopusCommon.Security;

/// <summary>
/// 跨系统单点登出的 Back-Channel 通知（服务端通道）。
///
/// 与 <see cref="CrossSystemSessionSignal"/>（前端 Cookie 信号）互补：
/// - 前端信号负责「立即清本地会话、跳登录页」；
/// - 本通道负责「服务端撤销旧 token」——即使有人绕过前端、直接拿旧 access_token
///   调 API，只要它是在登出之前签发的，也会被拒绝。
///
/// 传输：UMC 退出时用共享密钥 <c>UmcNotify:SharedSecret</c> 对 (sub, logoutAt) 做
/// HMAC-SHA256，POST 到各后端 <c>/api/internal/back-channel-logout</c>。后端验签后
/// 把「该 sub 的登出时间」写入 IDistributedCache（Redis 生产 / 内存开发）；
/// JWT 校验时比对 token.iat 与登出时间，早于登出时间的令牌一律拒绝。
///
/// 安全：密钥缺失时开发环境回退、生产环境 fail-closed（复用 InternalApiSecret 的策略）；
/// HMAC 恒定时间比较；logoutAt 带时钟偏移容忍，避免误杀刚登录的新令牌。
/// </summary>
public static class BackChannelLogout
{
    public const string SecretConfigKey = "UmcNotify:SharedSecret";
    /// <summary>兼容 UMC 既有的 Notify:SharedSecret 配置键。</summary>
    public const string LegacySecretConfigKey = "Notify:SharedSecret";
    public const string DevelopmentDefaultSecret = "umc-notify-secret-dev";
    public const string HeaderName = "X-BackChannel-Signature";
    public const string CacheKeyPrefix = "bcl:sub:";
    public const int ClockSkewSeconds = 60;

    public sealed record Payload(string Sub, long LogoutAtUtcSeconds);

    /// <summary>解析共享密钥：显式配置优先；开发/测试回退；生产缺失返回 null（fail-closed）。</summary>
    public static string? ResolveSecret(IConfiguration config, IHostEnvironment env)
    {
        var configured = config[SecretConfigKey];
        if (string.IsNullOrWhiteSpace(configured)) configured = config[LegacySecretConfigKey];
        if (!string.IsNullOrWhiteSpace(configured)) return configured;
        return env.IsDevelopment() || env.IsEnvironment("Test") ? DevelopmentDefaultSecret : null;
    }

    /// <summary>生成请求签名（UMC 侧调用）。body 必须与发送/验签的实际内容逐字节一致。</summary>
    public static string Sign(string secret, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var key = Encoding.UTF8.GetBytes(secret);
        return Convert.ToHexString(HMACSHA256.HashData(key, bytes));
    }

    /// <summary>序列化 payload 为规范 JSON（UMC 侧与 Sign 配套）。</summary>
    public static string Serialize(Payload payload) => JsonSerializer.Serialize(payload);

    /// <summary>恒定时间验签（后端侧调用）。</summary>
    public static bool Verify(string secret, string body, string? signature)
    {
        if (string.IsNullOrEmpty(signature)) return false;
        var expected = Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body)));
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(signature));
    }

    /// <summary>分布式缓存键。</summary>
    public static string CacheKey(string sub) => CacheKeyPrefix + sub;

    /// <summary>记录登出时间；只保留最近一次（后登录的新令牌不应被旧通知误杀）。</summary>
    public static async Task RevokeAsync(IDistributedCache cache, string sub, long logoutAt,
        CancellationToken ct = default)
    {
        var key = CacheKey(sub);
        var currentRaw = await cache.GetStringAsync(key, ct);
        if (long.TryParse(currentRaw, out var current) && current >= logoutAt) return;
        await cache.SetStringAsync(key, logoutAt.ToString(), new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(7),
        }, ct);
    }

    /// <summary>
    /// 令牌是否已被撤销：tokenSub 有登出记录，且令牌签发时间 iat 早于登出时间（含时钟偏移容忍）。
    /// 无缓存/无记录/解析失败一律视为未撤销（fail-open 于「放行」，但仅影响旧令牌的额外防护层，
    /// 主认证仍由 JWT 签名校验保证）。
    /// </summary>
    public static async Task<bool> IsRevokedAsync(IDistributedCache? cache, string? tokenSub,
        long tokenIatUtcSeconds, CancellationToken ct = default)
    {
        if (cache == null || string.IsNullOrEmpty(tokenSub)) return false;
        var raw = await cache.GetStringAsync(CacheKey(tokenSub), ct);
        if (!long.TryParse(raw, out var logoutAt)) return false;
        // iat 早于登出时间（留容忍窗）→ 登出前签发的旧令牌，拒绝
        return tokenIatUtcSeconds < logoutAt - ClockSkewSeconds;
    }

    /// <summary>
    /// 供各后端继承的接收端点基类。子类只需标注 [ApiController]/[Route] 并注入配置与环境。
    /// </summary>
    [ApiController]
    public abstract class BackChannelLogoutControllerBase : ControllerBase
    {
        private readonly IDistributedCache _cache;
        private readonly IConfiguration _config;
        private readonly IHostEnvironment _env;

        protected BackChannelLogoutControllerBase(IDistributedCache cache, IConfiguration config,
            IHostEnvironment env)
        {
            _cache = cache;
            _config = config;
            _env = env;
        }

        [HttpPost("~/api/internal/back-channel-logout")]
        public async Task<IActionResult> Receive(CancellationToken ct)
        {
            var secret = ResolveSecret(_config, _env);
            if (secret == null) return StatusCode(503); // 生产漏配密钥 → fail-closed

            // 原始 body 用于验签（必须与签名时完全一致）
            string body;
            using (var reader = new StreamReader(Request.Body, Encoding.UTF8))
                body = await reader.ReadToEndAsync(ct);

            if (!Verify(secret, body, Request.Headers[HeaderName].FirstOrDefault()))
                return Forbid();

            Payload? payload;
            try { payload = JsonSerializer.Deserialize<Payload>(body); }
            catch { return BadRequest(); }
            if (payload == null || string.IsNullOrWhiteSpace(payload.Sub)) return BadRequest();

            await RevokeAsync(_cache, payload.Sub, payload.LogoutAtUtcSeconds, ct);
            return Ok(new { code = 200, msg = "ok" });
        }
    }
}
