using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OctopusUMC.Api.Services;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// 存量回填 worker：开关打开时，**已经存在**的部门/用户/任职必须一次性补到 Keycloak。
///
/// 这是历史上重复踩过两次的坑——同步只挂在增删改的触发点上，于是「打开开关」
/// 对存量数据毫无作用：Keycloak 里只有 realm JSON 种进去的账号，
/// <c>/depts/*</c> 组织组也要等有人改动部门才出现。
/// 回填顺序必须是 组 → 用户 → 成员关系，否则 reconcile 会对着不存在的组空转。
/// </summary>
[Collection("KeycloakStaticTokenCache")]
public class KeycloakBackfillWorkerTests
{
    [Fact]
    public async Task BackfillAsync_ExistingData_PopulatesGroupsUsersAndMemberships()
    {
        var (provider, kc, conn) = KeycloakDeptSyncDispatcherTests.BuildProvider();
        using var _ = provider; using var __ = conn;

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Depts.AddRange(
                new Dept { DeptId = 31, ParentId = 0, DeptName = "技术部", OrderNum = 1, Status = 1 },
                new Dept { DeptId = 32, ParentId = 0, DeptName = "市场部", OrderNum = 2, Status = 1 });
            db.Users.Add(new User { UserId = 51, UserName = "alice", NickName = "Alice", Status = 1 });
            db.UserDepts.Add(new UserDept { UserId = 51, DeptId = 31, IsPrimary = true });
            db.UserDepts.Add(new UserDept { UserId = 51, DeptId = 32, IsPrimary = false });
            db.SaveChanges();
        }

        var worker = new KeycloakBackfillWorker(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<KeycloakBackfillWorker>.Instance);
        await worker.BackfillAsync();

        kc.Paths.Should().Contain("/depts/d31");
        kc.Paths.Should().Contain("/depts/d32");
        kc.UserCreateCalls.Should().Be(1, "存量用户应被 upsert 到 Keycloak");
        kc.Memberships.Select(m => m.GroupPath).Should().Contain(["/depts/d31", "/depts/d32"],
            "一人多部门（主/兼）都应落到组织组成员关系");

        // 顺序：组先建好，之后才可能把用户加进去
        // （建子组走 POST /groups/{parentId}/children，不能只匹配以 /groups 结尾的路径）
        var firstGroupCreate = kc.Log.FindIndex(l => l.StartsWith("POST ") && l.Contains("/groups"));
        var firstJoin = kc.Log.FindIndex(l => l.StartsWith("PUT ") && l.Contains("/users/") && l.Contains("/groups/"));
        firstGroupCreate.Should().BeGreaterThanOrEqualTo(0);
        firstJoin.Should().BeGreaterThan(firstGroupCreate,
            "成员关系指向的组必须先存在，否则 reconcile 对着不存在的组失败");
    }

    [Fact]
    public async Task BackfillAsync_Rerun_IsIdempotent()
    {
        var (provider, kc, conn) = KeycloakDeptSyncDispatcherTests.BuildProvider();
        using var _ = provider; using var __ = conn;

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Depts.Add(new Dept { DeptId = 41, ParentId = 0, DeptName = "行政部", OrderNum = 1, Status = 1 });
            db.Users.Add(new User { UserId = 61, UserName = "bob", NickName = "Bob", Status = 1 });
            db.UserDepts.Add(new UserDept { UserId = 61, DeptId = 41, IsPrimary = true });
            db.SaveChanges();
        }

        var worker = new KeycloakBackfillWorker(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<KeycloakBackfillWorker>.Instance);
        await worker.BackfillAsync();
        var groups = kc.GroupCreateCalls;
        await worker.BackfillAsync();

        kc.GroupCreateCalls.Should().Be(groups, "重复回填不应再建已存在的组（Keycloak 会返回 409）");
        kc.Paths.Should().Contain("/depts/d41");
    }

    [Fact]
    public async Task BackfillAsync_SyncDisabled_MakesNoHttpCalls()
    {
        var (provider, kc, conn) = KeycloakDeptSyncDispatcherTests.BuildProvider(enabled: false);
        using var _ = provider; using var __ = conn;

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Depts.Add(new Dept { DeptId = 51, ParentId = 0, DeptName = "关闭态部门", OrderNum = 1, Status = 1 });
            db.SaveChanges();
        }

        var worker = new KeycloakBackfillWorker(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<KeycloakBackfillWorker>.Instance);
        await worker.BackfillAsync();

        kc.Log.Should().BeEmpty("SyncEnabled=false 时回填应整体跳过");
    }
}
