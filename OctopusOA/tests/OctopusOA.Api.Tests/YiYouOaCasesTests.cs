using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusOA.Api.Persistence;

namespace OctopusOA.Api.Tests;

/// <summary>
/// 易尤集团 / 易潮玩 OA 案例种子（YE-34/35）：人员、组织、审批、公告、考勤、会议
/// 与 REQUIREMENTS_YIYOU_SIMULATION.md 对齐，且按业务键幂等、不破坏既有章鱼科技数据。
/// </summary>
public class YiYouOaCasesTests
{
    private static (OaDbContext db, SqliteConnection conn) FreshDb()
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<OaDbContext>().UseSqlite(conn).Options;
        var db = new OaDbContext(options);
        db.Database.EnsureCreated();
        return (db, conn);
    }

    [Fact]
    public void Seed_PopulatesYiYouOrgUsersAndCaseData()
    {
        var (db, conn) = FreshDb();
        using var _ = conn;
        using var __ = db;

        OaDbSeeder.Seed(db);

        // 组织树与 UMC 契约一致
        foreach (var (id, _, name, _) in DemoCompanyProfile.Departments)
            db.OaDepts.SingleOrDefault(d => d.DeptId == id)?.DeptName.Should().Be(name);

        // 同步用户与角色
        var admin = db.SyncUsers.Single(u => u.UserName == DemoCompanyProfile.YiYouAdminUserName);
        admin.UmcUserId.Should().Be(DemoCompanyProfile.YiYouAdminUserId);
        admin.OaRoles.Should().Contain("yiyi_oa_admin"); // 专属角色，不污染既有 oa_admin 审批链
        foreach (var (uid, userName) in new[]
        {
            (DemoCompanyProfile.BuyerLiMeiUserId, DemoCompanyProfile.BuyerLiMeiUserName),
            (DemoCompanyProfile.McHuangJianweiUserId, DemoCompanyProfile.McHuangJianweiUserName),
            (DemoCompanyProfile.WarehouseCaiMingUserId, DemoCompanyProfile.WarehouseCaiMingUserName),
        })
        {
            var u = db.SyncUsers.Single(x => x.UserName == userName);
            u.UmcUserId.Should().Be(uid);
            u.OaRoles.Should().Contain("yiyi_oa_user"); // 专属角色，不参与既有章鱼科技 oa_user 会签
        }

        // 岗位归属与在职花名册
        db.OaUserDepts.Single(x => x.UmcUserId == DemoCompanyProfile.WarehouseCaiMingUserId && x.DeptId == 506)
            .PostName.Should().Be("仓库主管");
        db.OaUserDepts.Any(x => x.UmcUserId == DemoCompanyProfile.SalesRepLiSiUserId && x.DeptId == 507)
            .Should().BeTrue();
        db.Employees.Count(e => e.Status == "active" && e.UmcUserId >= 510).Should().Be(4);
        db.Employees.Any(e => e.Status == "active" && e.UmcUserId == DemoCompanyProfile.SalesRepLiSiUserId).Should().BeTrue();

        // 案例审批（旧审批中心 + 图流程引擎，BusinessKey 幂等）
        db.Approvals.Any(a => a.Title.Contains("RFQ-20261220-001")).Should().BeTrue();
        db.FlowInstances.Any(i => i.BusinessKey == "yiyi:rfq-20261220-001").Should().BeTrue();
        db.FlowInstances.Any(i => i.BusinessKey == "yiyi:cc-cm-001").Should().BeTrue();
        db.FlowDefinitions.Count().Should().Be(4); // 不新增流程定义，守住既有测试契约

        // 公告、考勤、会议
        db.OaNotices.Any(n => n.Title.Contains("YE-35") && n.Source == "yiyi").Should().BeTrue();
        db.Attendances.Any(a => a.UmcUserId == DemoCompanyProfile.WarehouseCaiMingUserId && a.Date == "2026-12-21").Should().BeTrue();
        db.MeetingBookings.Any(b => b.Title.Contains("YE-35")).Should().BeTrue();

        // 既有章鱼科技数据未受损
        db.OaDepts.Any(d => d.DeptName == "章鱼科技有限公司").Should().BeTrue();
        db.SyncUsers.Any(u => u.UserName == "zhangsan").Should().BeTrue();
    }

    [Fact]
    public void Seed_YiYouCases_IsIdempotent()
    {
        var (db, conn) = FreshDb();
        using var _ = conn;
        using var __ = db;

        OaDbSeeder.Seed(db);
        var snapshot = (
            Depts: db.OaDepts.Count(),
            Users: db.SyncUsers.Count(),
            UserDepts: db.OaUserDepts.Count(),
            Employees: db.Employees.Count(),
            Approvals: db.Approvals.Count(),
            FlowInstances: db.FlowInstances.Count(),
            FlowTasks: db.FlowTasks.Count(),
            Notices: db.OaNotices.Count(),
            Attendances: db.Attendances.Count(),
            Rooms: db.MeetingRooms.Count(),
            Bookings: db.MeetingBookings.Count());

        OaDbSeeder.Seed(db);

        db.OaDepts.Count().Should().Be(snapshot.Depts);
        db.SyncUsers.Count().Should().Be(snapshot.Users);
        db.OaUserDepts.Count().Should().Be(snapshot.UserDepts);
        db.Employees.Count().Should().Be(snapshot.Employees);
        db.Approvals.Count().Should().Be(snapshot.Approvals);
        db.FlowInstances.Count().Should().Be(snapshot.FlowInstances);
        db.FlowTasks.Count().Should().Be(snapshot.FlowTasks);
        db.OaNotices.Count().Should().Be(snapshot.Notices);
        db.Attendances.Count().Should().Be(snapshot.Attendances);
        db.MeetingRooms.Count().Should().Be(snapshot.Rooms);
        db.MeetingBookings.Count().Should().Be(snapshot.Bookings);
    }

    [Fact]
    public void Seed_ReclaimsUmcUserIdOccupiedByTestResidue()
    {
        var (db, conn) = FreshDb();
        using var _ = conn;
        using var __ = db;

        OaDbSeeder.Seed(db);

        // 模拟开发库残留：测试账号误占 511/512/513 的 UmcUserId
        db.SyncUsers.AddRange(
            new SyncUser { UmcUserId = 511, UserName = "aoptest_residue", NickName = "AOP测试", OaRoles = new() { "oa_user" } },
            new SyncUser { UmcUserId = 512, UserName = "delete_me_residue", NickName = "待删除", OaRoles = new() { "oa_user" } },
            new SyncUser { UmcUserId = 513, UserName = "perm_residue", NickName = "权限测试", OaRoles = new() { "oa_user" } });
        db.SaveChanges();

        OaDbSeeder.Seed(db);

        db.SyncUsers.Single(u => u.UserName == DemoCompanyProfile.BuyerLiMeiUserName)
            .UmcUserId.Should().Be(DemoCompanyProfile.BuyerLiMeiUserId);
        db.SyncUsers.Single(u => u.UserName == DemoCompanyProfile.McHuangJianweiUserName)
            .UmcUserId.Should().Be(DemoCompanyProfile.McHuangJianweiUserId);
        db.SyncUsers.Single(u => u.UserName == DemoCompanyProfile.WarehouseCaiMingUserName)
            .UmcUserId.Should().Be(DemoCompanyProfile.WarehouseCaiMingUserId);
        db.SyncUsers.Count(u => u.UserName == "aoptest_residue").Should().Be(1);
        db.SyncUsers.Where(u => u.UserName.EndsWith("_residue")).All(u => u.UmcUserId < 0).Should().BeTrue();
    }
}
