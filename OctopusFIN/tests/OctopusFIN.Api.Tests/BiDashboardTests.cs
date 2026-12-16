using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusFIN.Api.Persistence;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Tests;

/// <summary>
/// 角色化 BI 看板口径与数据隔离校验。
/// 重点：业务员看板只能看到本人数据（服务端强制过滤），这是安全边界不是体验问题。
/// </summary>
public class BiDashboardTests
{
    private static (FinDbContext db, BiService svc) NewDb()
    {
        var conn = new SqliteConnection($"Data Source=fin_bi_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        var opt = new DbContextOptionsBuilder<FinDbContext>().UseSqlite(conn).Options;
        var db = new FinDbContext(opt);
        db.Database.EnsureCreated();
        FinDbSeeder.Seed(db);
        return (db, new BiService(db));
    }

    [Fact]
    public async Task CeoDashboard_MatchesPostedRevenueAndCogs()
    {
        var (db, svc) = NewDb();
        using var _ = db;

        var d = await svc.GetCeoAsync(null, null);

        // 收入/成本口径：6001 贷方 / 6401 借方（已过账）
        var expectedRevenue = await db.VoucherEntries
            .Where(e => e.AccountCode == "6001" && db.Vouchers.Any(v => v.VoucherId == e.VoucherId && v.Status == "posted"))
            .SumAsync(e => e.CreditAmount);
        var expectedCogs = await db.VoucherEntries
            .Where(e => e.AccountCode == "6401" && db.Vouchers.Any(v => v.VoucherId == e.VoucherId && v.Status == "posted"))
            .SumAsync(e => e.DebitAmount);

        d.Revenue.Should().Be(expectedRevenue);
        d.Cogs.Should().Be(expectedCogs);
        d.GrossProfit.Should().Be(d.Revenue - d.Cogs);
        d.GrossMargin.Should().Be(d.Revenue == 0 ? 0 : Math.Round((d.Revenue - d.Cogs) / d.Revenue * 100m, 2));

        // 易潮玩链路已带维度，排行不应为空
        d.ByProduct.Should().NotBeEmpty();
        d.ByChannel.Should().NotBeEmpty();
        d.ByCustomer.Should().NotBeEmpty();
        d.BySalesRep.Should().NotBeEmpty();
    }

    [Fact]
    public async Task CeoDashboard_ProductRank_ReflectsRealMargin()
    {
        var (db, svc) = NewDb();
        using var _ = db;

        var d = await svc.GetCeoAsync(null, null);
        var blindBox = d.ByProduct.Single(p => p.DimensionId == DemoCompanyProfile.ProductIdFor("MC-FRXX-LM-054-A"));

        // 郭志业 500 只盲盒：收入 500×68=34000，成本 500×14.25=7125
        blindBox.Revenue.Should().Be(34000m);
        blindBox.Cogs.Should().Be(7125m);
        blindBox.GrossProfit.Should().Be(34000m - 7125m);
    }

    [Fact]
    public async Task SalesDashboard_OnlyReturnsOwnData()
    {
        var (db, svc) = NewDb();
        using var _ = db;

        var lisi = await svc.GetSalesAsync(DemoCompanyProfile.SalesRepLiSiUserId, null);
        lisi.OrderAmount.Should().BeGreaterThan(0, "李四有归属本人的已过账收入");
        lisi.Customers.Should().NotBeEmpty();
        lisi.SalesRepId.Should().Be(DemoCompanyProfile.SalesRepLiSiUserId);

        // 其他业务员（无任何分录）必须拿到空数据——数据范围由服务端强制
        var other = await svc.GetSalesAsync(99999L, null);
        other.OrderAmount.Should().Be(0);
        other.Cogs.Should().Be(0);
        other.Customers.Should().BeEmpty();
        other.ByProduct.Should().BeEmpty();
    }

    [Fact]
    public async Task AccountantDashboard_ReportsBalancedTrialAndAlerts()
    {
        var (db, svc) = NewDb();
        using var _ = db;

        var d = await svc.GetAccountantAsync(null);

        d.TrialDebit.Should().Be(d.TrialCredit, "已过账凭证借贷必须平衡");
        d.IsBalanced.Should().BeTrue();
        d.CurrentPeriodCode.Should().NotBeNullOrEmpty();
        d.BySource.Should().NotBeEmpty();
        // 角色镜像已落地
        (await svc.GetRoleAsync(DemoCompanyProfile.SalesRepLiSiUserId))
            .Should().Be(DemoCompanyProfile.FinRoles.Sales);
        (await svc.GetRoleAsync(99999L)).Should().BeEmpty();
    }
}
