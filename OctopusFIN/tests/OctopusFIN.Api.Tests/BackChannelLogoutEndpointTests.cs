using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OctopusCommon.Security;
using System.Net;
using System.Text;

namespace OctopusFIN.Api.Tests;

/// <summary>
/// FIN back-channel 登出接收端点集成测试：
/// - 正确签名 → 200，并在缓存写入该 sub 的登出时间；
/// - 错误签名 → 拒绝（403）；
/// - 旧令牌判定为撤销、新令牌放行。
/// </summary>
public class BackChannelLogoutEndpointTests : IClassFixture<FinTestFactory>
{
    private readonly FinTestFactory _factory;
    private const string Secret = BackChannelLogout.DevelopmentDefaultSecret; // Test 环境回退值

    public BackChannelLogoutEndpointTests(FinTestFactory factory) => _factory = factory;

    [Fact]
    public async Task ValidSignature_WritesRevocation_AndRejectsOldToken()
    {
        var client = _factory.CreateClient();
        var logoutAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var body = BackChannelLogout.Serialize(new BackChannelLogout.Payload("3", logoutAt));
        var sig = BackChannelLogout.Sign(Secret, body);

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/internal/back-channel-logout");
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        req.Headers.Add(BackChannelLogout.HeaderName, sig);
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = _factory.Services.CreateScope();
        var cache = scope.ServiceProvider.GetRequiredService<IDistributedCache>();
        (await BackChannelLogout.IsRevokedAsync(cache, "3", logoutAt - 3600)).Should().BeTrue();
        (await BackChannelLogout.IsRevokedAsync(cache, "3", logoutAt + 10)).Should().BeFalse();
    }

    [Fact]
    public async Task InvalidSignature_IsRejected()
    {
        var client = _factory.CreateClient();
        var body = BackChannelLogout.Serialize(new BackChannelLogout.Payload("3", DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/internal/back-channel-logout");
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        req.Headers.Add(BackChannelLogout.HeaderName, "deadbeef");
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
