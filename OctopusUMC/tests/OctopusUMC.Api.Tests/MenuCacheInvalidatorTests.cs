using FluentAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging.Abstractions;
using OctopusUMC.Api.Services;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// MenuCacheInvalidator 容错测试：缓存后端不可用时不得向外抛异常。
/// 回归场景：Redis TLS/认证失败时 Invalidate() 抛异常，导致 UMC 启动即崩溃、登录失效。
/// </summary>
public class MenuCacheInvalidatorTests
{
    /// <summary>可控假缓存：ThrowOnAccess=true 时所有操作抛异常，模拟 Redis 不可用。</summary>
    private sealed class FakeCache : IDistributedCache
    {
        public bool ThrowOnAccess { get; set; }
        private readonly Dictionary<string, byte[]> _store = new();

        private void Guard()
        {
            if (ThrowOnAccess)
                throw new InvalidOperationException("simulated Redis connection failure");
        }

        public byte[]? Get(string key)
        {
            Guard();
            return _store.TryGetValue(key, out var v) ? v : null;
        }

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Task.FromResult(Get(key));

        public void Refresh(string key) => Guard();

        public Task RefreshAsync(string key, CancellationToken token = default)
        {
            Guard();
            return Task.CompletedTask;
        }

        public void Remove(string key)
        {
            Guard();
            _store.Remove(key);
        }

        public Task RemoveAsync(string key, CancellationToken token = default)
        {
            Remove(key);
            return Task.CompletedTask;
        }

        public void Set(string key, byte[] value, DistributedCacheEntryOptions options)
        {
            Guard();
            _store[key] = value;
        }

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
        {
            Set(key, value, options);
            return Task.CompletedTask;
        }
    }

    private static MenuCacheInvalidator Create(FakeCache cache) =>
        new(cache, NullLogger<MenuCacheInvalidator>.Instance);

    [Fact]
    public void Invalidate_WhenCacheUnavailable_DoesNotThrow()
    {
        var sut = Create(new FakeCache { ThrowOnAccess = true });

        var act = () => sut.Invalidate();

        act.Should().NotThrow();
    }

    [Fact]
    public void CurrentVersion_WhenCacheUnavailable_ReturnsFallbackWithoutThrowing()
    {
        var sut = Create(new FakeCache { ThrowOnAccess = true });

        string? version = null;
        var act = () => version = sut.CurrentVersion();

        act.Should().NotThrow();
        version.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Invalidate_WithHealthyCache_AdvancesVersion()
    {
        var sut = Create(new FakeCache());

        sut.CurrentVersion().Should().Be("0");
        sut.Invalidate();
        sut.CurrentVersion().Should().Be("1");
        sut.Invalidate();
        sut.CurrentVersion().Should().Be("2");
    }
}
