using FluentAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OctopusCommon.Security;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// Back-channel 登出共享组件回归：
/// - HMAC 签名/验签（含篡改检测）；
/// - 登出时间写入缓存的幂等（只保留最近一次）；
/// - 令牌撤销判断（旧令牌拒绝 / 新令牌放行 / 时钟偏移容忍）。
/// </summary>
public class BackChannelLogoutTests
{
    private const string Secret = "umc-notify-secret-dev";

    private static IDistributedCache NewCache() =>
        new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

    [Fact]
    public void Sign_And_Verify_RoundTrip()
    {
        var payload = new BackChannelLogout.Payload("3", 1765880000);
        var body = BackChannelLogout.Serialize(payload);
        var sig = BackChannelLogout.Sign(Secret, body);

        BackChannelLogout.Verify(Secret, body, sig).Should().BeTrue();
    }

    [Fact]
    public void Verify_Rejects_Tampered_Body_Or_Wrong_Secret()
    {
        var body = BackChannelLogout.Serialize(new BackChannelLogout.Payload("3", 1765880000));
        var sig = BackChannelLogout.Sign(Secret, body);

        BackChannelLogout.Verify("wrong-secret", body, sig).Should().BeFalse();
        BackChannelLogout.Verify(Secret, body + " ", sig).Should().BeFalse();
        BackChannelLogout.Verify(Secret, body, null).Should().BeFalse();
    }

    [Fact]
    public async Task Revoke_Keeps_Latest_LogoutTime_Only()
    {
        var cache = NewCache();
        await BackChannelLogout.RevokeAsync(cache, "3", 1000);
        await BackChannelLogout.RevokeAsync(cache, "3", 900); // 更早 → 忽略
        (await cache.GetStringAsync(BackChannelLogout.CacheKey("3"))).Should().Be("1000");

        await BackChannelLogout.RevokeAsync(cache, "3", 1100); // 更晚 → 覆盖
        (await cache.GetStringAsync(BackChannelLogout.CacheKey("3"))).Should().Be("1100");
    }

    [Fact]
    public async Task IsRevoked_OldToken_Rejected_NewToken_Allowed()
    {
        var cache = NewCache();
        var logoutAt = 1_700_000_000L;
        await BackChannelLogout.RevokeAsync(cache, "3", logoutAt);

        // 登出前很久签发的旧令牌 → 撤销
        (await BackChannelLogout.IsRevokedAsync(cache, "3", logoutAt - 3600)).Should().BeTrue();
        // 登出后签发的新令牌 → 放行
        (await BackChannelLogout.IsRevokedAsync(cache, "3", logoutAt + 10)).Should().BeFalse();
        // 容忍窗内的令牌 → 放行（避免误杀）
        (await BackChannelLogout.IsRevokedAsync(cache, "3", logoutAt - 30)).Should().BeFalse();
        // 其它用户 → 放行
        (await BackChannelLogout.IsRevokedAsync(cache, "5", logoutAt - 3600)).Should().BeFalse();
        // 无缓存 → 放行（fail-open 于额外防护层）
        (await BackChannelLogout.IsRevokedAsync(null, "3", logoutAt - 3600)).Should().BeFalse();
    }
}
