using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OctopusUMC.Api.Services;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Json;

namespace OctopusUMC.Api.Tests;

/// <summary>与 KeycloakSyncServiceTests 共享 KeycloakSyncService 的静态 token 缓存，串行执行避免串扰</summary>
[CollectionDefinition("KeycloakStaticTokenCache", DisableParallelization = true)]
public class KeycloakStaticTokenCacheCollection { }

/// <summary>
/// KeycloakUserSyncDispatcher —— 独立作用域同步调度器。
///
/// 覆盖两个回归点：
/// 1. 管理员建号会**先建 Keycloak 账号、再同步密码**（此前只建号不设密，用户登不进 Keycloak 应用）。
/// 2. 同步走**独立作用域**：以可 await 的 Task 形式暴露，不依赖已释放的请求作用域。
///
/// 用内存 SQLite + 自定义 HttpMessageHandler 截获 Keycloak Admin REST 调用。
/// </summary>
[Collection("KeycloakStaticTokenCache")]
public class KeycloakUserSyncDispatcherTests
{
    private static IConfiguration BuildConfig(bool enabled) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Keycloak:BaseUrl"] = "http://fake-kc",
            ["Keycloak:Realm"] = "octopus",
            ["Keycloak:SyncBotClientId"] = "umc-sync-bot",
            ["Keycloak:SyncBotClientSecret"] = "secret",
            ["Keycloak:SyncEnabled"] = enabled ? "true" : "false",
        }!).Build();

    /// <summary>重置 KeycloakSyncService 内部静态 token 缓存（每个测试独立）</summary>
    private static void ResetTokenCache()
    {
        var t = typeof(KeycloakSyncService);
        t.GetField("_cachedToken", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(null, null);
        t.GetField("_cachedTokenExpiry", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            ?.SetValue(null, DateTime.MinValue);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();
        public List<string> Bodies { get; } = new();
        public bool UserExists;
        public int TokenCalls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Requests.Add(req);
            Bodies.Add(req.Content is null ? "" : await req.Content.ReadAsStringAsync(ct));
            var path = req.RequestUri!.AbsolutePath;

            if (path.EndsWith("/protocol/openid-connect/token"))
            {
                TokenCalls++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { access_token = "fake-jwt", expires_in = 300 }),
                };
            }

            if (req.Method == HttpMethod.Get && path.EndsWith("/users"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(UserExists ? new[] { new { id = "kc-guid" } } : Array.Empty<object>()),
                };
            }

            if (req.Method == HttpMethod.Post && path.EndsWith("/users"))
            {
                UserExists = true;
                var created = new HttpResponseMessage(HttpStatusCode.Created);
                created.Headers.Location = new Uri("http://fake-kc/admin/realms/octopus/users/kc-guid");
                return created;
            }

            if (req.Method == HttpMethod.Delete)
            {
                UserExists = false;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler) { Timeout = TimeSpan.FromSeconds(5) };
    }

    /// <summary>构建带 Fake HttpClient + 内存库的容器，返回调度器与请求记录器</summary>
    private static (KeycloakUserSyncDispatcher Dispatcher, FakeHandler Handler, ServiceProvider Provider, SqliteConnection Conn)
        Build(bool enabled)
    {
        ResetTokenCache();
        var handler = new FakeHandler();
        var conn = new SqliteConnection($"Data Source=umc_sync_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(handler);
        services.AddSingleton<IHttpClientFactory>(new FakeFactory(handler));
        services.AddSingleton(BuildConfig(enabled));
        services.AddDbContext<ApplicationDbContext>(opt => opt.UseSqlite(conn));
        services.AddScoped<KeycloakSyncService>();
        services.AddSingleton<KeycloakUserSyncDispatcher>();

        var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
            scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreated();

        return (provider.GetRequiredService<KeycloakUserSyncDispatcher>(), handler, provider, conn);
    }

    [Fact]
    public async Task SyncUserAsync_NewUserWithPassword_CreatesThenResetsPassword()
    {
        var (dispatcher, handler, provider, conn) = Build(enabled: true);
        using var _ = provider;
        using var __ = conn;

        var user = new User { UserId = 42, UserName = "newbie", NickName = "新员工", Email = "newbie@octopus.com", Status = 1 };

        await dispatcher.SyncUserAsync(user, "Init@123");

        // 1) 新建 Keycloak 账号
        handler.Requests.Should().Contain(r =>
            r.Method == HttpMethod.Post && r.RequestUri!.AbsolutePath.EndsWith("/users"));

        // 2) 建号后同步密码（此前缺失，导致新员工无法登录 Keycloak 应用）
        var resetIdx = handler.Requests.FindIndex(r =>
            r.Method == HttpMethod.Put && r.RequestUri!.AbsolutePath.EndsWith("/reset-password"));
        resetIdx.Should().BeGreaterThanOrEqualTo(0);
        handler.Bodies[resetIdx].Should().Contain("Init@123");
    }

    [Fact]
    public async Task SyncUserAsync_Disabled_MakesNoHttpCalls()
    {
        var (dispatcher, handler, provider, conn) = Build(enabled: false);
        using var _ = provider;
        using var __ = conn;

        await dispatcher.SyncUserAsync(new User { UserId = 7, UserName = "ghost", Status = 1 }, "Pwd@123");

        handler.Requests.Should().BeEmpty("SyncEnabled=false 时不应发起任何 Keycloak 调用");
    }

    [Fact]
    public async Task DeleteUserAsync_ExistingUser_IssuesDelete()
    {
        var (dispatcher, handler, provider, conn) = Build(enabled: true);
        using var _ = provider;
        using var __ = conn;

        handler.UserExists = true;

        await dispatcher.DeleteUserAsync("zhangsan");

        handler.Requests.Should().Contain(r =>
            r.Method == HttpMethod.Delete && r.RequestUri!.AbsolutePath.EndsWith("/users/kc-guid"));
    }
}