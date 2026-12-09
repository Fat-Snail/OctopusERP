using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OctopusUMC.Api.Services;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// 部门 → Keycloak Groups 同步调度器（M2 欠债补齐）。
///
/// 锁住四件事：
/// 1. 部门新建/改名会在 Keycloak 里确保 <c>/depts/d{DeptId}</c> 存在，且**用 ID 不用部门名**
///    （改名留孤儿组、让已下发 token 失效是历史上的真实坑）。
/// 2. 部门删除会先把该部门下的成员逐个移出，再删组，不留悬空成员关系。
/// 3. 用户任职 reconcile **只动 /depts 前缀**，绝不碰零售业务组 /tenants/*。
/// 4. SyncEnabled=false 时零 HTTP 调用。
/// </summary>
[Collection("KeycloakStaticTokenCache")]
public class KeycloakDeptSyncDispatcherTests
{
    internal static IConfiguration BuildConfig(bool enabled) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Keycloak:BaseUrl"] = "http://fake-kc",
            ["Keycloak:Realm"] = "octopus",
            ["Keycloak:SyncBotClientId"] = "umc-sync-bot",
            ["Keycloak:SyncBotClientSecret"] = "secret",
            ["Keycloak:SyncEnabled"] = enabled ? "true" : "false",
        }!).Build();

    /// <summary>重置两个服务各自持有的静态 admin token 缓存（每个测试独立）</summary>
    internal static void ResetTokenCaches()
    {
        foreach (var t in new[] { typeof(KeycloakSyncService), typeof(KeycloakGroupService) })
        {
            t.GetField("_cachedToken", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(null, null);
            t.GetField("_cachedTokenExpiry", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(null, DateTime.MinValue);
        }
    }

    internal static (ServiceProvider Provider, FakeKeycloakAdmin Kc, SqliteConnection Conn)
        BuildProvider(bool enabled = true)
    {
        ResetTokenCaches();
        var kc = new FakeKeycloakAdmin();
        var conn = new SqliteConnection($"Data Source=umc_kcdept_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(kc);
        services.AddSingleton<IHttpClientFactory>(new FakeFactory(kc));
        services.AddSingleton(BuildConfig(enabled));
        services.AddDbContext<ApplicationDbContext>(opt => opt.UseSqlite(conn));
        services.AddScoped<KeycloakSyncService>();
        services.AddScoped<KeycloakGroupService>();
        services.AddSingleton<KeycloakUserSyncDispatcher>();
        services.AddSingleton<KeycloakDeptSyncDispatcher>();

        var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
            scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreated();

        return (provider, kc, conn);
    }

    internal sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler) { Timeout = TimeSpan.FromSeconds(5) };
    }

    private static (KeycloakDeptSyncDispatcher D, ServiceProvider Provider, FakeKeycloakAdmin Kc, SqliteConnection Conn)
        Build(bool enabled = true)
    {
        var (provider, kc, conn) = BuildProvider(enabled);
        return (provider.GetRequiredService<KeycloakDeptSyncDispatcher>(), provider, kc, conn);
    }

    internal static async Task SeedUserAsync(ServiceProvider provider, long userId, string userName, params long[] deptIds)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Users.Add(new User { UserId = userId, UserName = userName, NickName = userName, Status = 1 });
        foreach (var d in deptIds)
            db.UserDepts.Add(new UserDept { UserId = userId, DeptId = d, IsPrimary = d == deptIds[0] });
        await db.SaveChangesAsync();
    }

    // ── 1. 建组 ────────────────────────────────────────────

    [Fact]
    public async Task SyncDeptAsync_CreatesGroupAtDeptIdPath()
    {
        var (d, _, kc, conn) = Build();
        using var _ = kc; using var __ = conn;

        await d.SyncDeptAsync(7);

        kc.Paths.Should().Contain("/depts/d7", "部门组按 ID 定位，改名不留孤儿组");
        KeycloakDeptSyncDispatcher.GroupPathFor(7).Should().Be("/depts/d7");
    }

    [Fact]
    public async Task SyncDeptAsync_ExistingGroup_IsIdempotent()
    {
        var (d, _, kc, conn) = Build();
        using var _ = kc; using var __ = conn;

        await d.SyncDeptAsync(9);
        var first = kc.GroupCreateCalls;
        await d.SyncDeptAsync(9);

        kc.GroupCreateCalls.Should().Be(first, "已存在的组不应重复创建（否则 Keycloak 返回 409）");
    }

    [Fact]
    public async Task SyncDeptAsync_Disabled_MakesNoHttpCalls()
    {
        var (d, _, kc, conn) = Build(enabled: false);
        using var _ = kc; using var __ = conn;

        await d.SyncDeptAsync(1);

        kc.Log.Should().BeEmpty("SyncEnabled=false 时不应发起任何 Keycloak 调用");
    }

    // ── 2. 删部门：先清成员再删组 ──────────────────────────

    [Fact]
    public async Task DeleteDeptAsync_RemovesMembersThenGroup()
    {
        var (d, provider, kc, conn) = Build();
        using var _ = provider; using var __ = conn;

        await SeedUserAsync(provider, 11, "deptmember", 7);
        kc.Users["deptmember"] = "kc-11";
        var gid = kc.Add("/depts/d7");
        kc.Memberships.Add(("kc-11", "/depts/d7"));

        await d.DeleteDeptAsync(7);

        kc.Paths.Should().NotContain("/depts/d7", "部门删除后组必须一并清理");
        kc.Memberships.Should().BeEmpty("成员关系不能指向已删除的组");
        kc.Log.Should().Contain($"DELETE /admin/realms/octopus/users/kc-11/groups/{gid}");
    }

    [Fact]
    public async Task DeleteDeptAsync_GroupMissing_IsNotAnError()
    {
        var (d, _, kc, conn) = Build();
        using var _ = kc; using var __ = conn;

        await d.DeleteDeptAsync(404);

        kc.Paths.Should().NotContain("/depts/d404");
    }

    // ── 3. 任职 reconcile：只动受管前缀 ────────────────────

    [Fact]
    public async Task SyncUserDeptsAsync_ReconcilesOnlyManagedPrefix()
    {
        var (d, provider, kc, conn) = Build();
        using var _ = provider; using var __ = conn;

        // UMC：用户从部门 1 调到部门 2
        await SeedUserAsync(provider, 21, "mover", 2);
        kc.Users["mover"] = "kc-21";
        kc.Add("/depts/d1");
        kc.Add("/depts/d2");
        kc.Add("/tenants/t_shanghai_001");
        // Keycloak 现状：在旧部门组 + 一个零售业务组
        kc.Memberships.Add(("kc-21", "/depts/d1"));
        kc.Memberships.Add(("kc-21", "/tenants/t_shanghai_001"));

        await d.SyncUserDeptsAsync(21);

        kc.IsMember("kc-21", "/depts/d2").Should().BeTrue("新部门应加入");
        kc.IsMember("kc-21", "/depts/d1").Should().BeFalse("旧部门应移出");
        kc.IsMember("kc-21", "/tenants/t_shanghai_001").Should().BeTrue(
            "安全边界：一次调部门绝不能清掉零售业务组关系");
    }

    [Fact]
    public async Task SyncUserDeptsAsync_UnknownUser_IsNoop()
    {
        var (d, _, kc, conn) = Build();
        using var _ = kc; using var __ = conn;

        await d.SyncUserDeptsAsync(999);

        kc.Memberships.Should().BeEmpty();
    }

    // ── 4. 失败不影响主流程 ────────────────────────────────

    [Fact]
    public async Task SyncDeptAsync_KeycloakUnreachable_DoesNotPropagate()
    {
        var (d, _, kc, conn) = Build();
        using var _ = kc; using var __ = conn;

        // 组织组同步是最终一致性补充：Keycloak 侧异常不能让 UMC 的部门写操作失败
        var act = () => d.SyncDeptAsync(12345);
        await act.Should().NotThrowAsync();
    }
}
