using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusFIN.Api.Persistence;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Tests;

/// <summary>
/// 应收应付账龄分析与付款计划口径校验（FIN_SYSTEM_PLAN Phase 1 遗留项补齐）。
/// 重点：余额口径、桶边界、逾期判定、closed 发票不计入、付款计划分桶。
/// </summary>
public class ArApAgingTests
{
    private static (FinDbContext db, AgingService svc) NewDb()
    {
        var conn = new SqliteConnection($"Data Source=fin_aging_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        var opt = new DbContextOptionsBuilder<FinDbContext>().UseSqlite(conn).Options;
        var db = new FinDbContext(opt);
        db.Database.EnsureCreated();
        return (db, new AgingService(db));
    }

    private static FinArInvoice Ar(string no, decimal amount, decimal received, DateTime date, DateTime? due, string status = "partial") =>
        new()
        {
            InvoiceNo = no, CustomerName = $"客户-{no}", Amount = amount, ReceivedAmount = received,
            InvoiceDate = date, DueDate = due, Status = status, CreatedAt = DateTime.UtcNow,
        };

    private static FinApInvoice Ap(string no, decimal amount, decimal paid, DateTime date, DateTime? due, string status = "partial") =>
        new()
        {
            InvoiceNo = no, SupplierName = $"供应商-{no}", Amount = amount, PaidAmount = paid,
            InvoiceDate = date, DueDate = due, Status = status, CreatedAt = DateTime.UtcNow,
        };

    [Fact]
    public async Task ContractBucketBoundaries_AreStable()
    {
        DemoCompanyProfile.AgingBucketFor(0).Should().Be("0-30 天");
        DemoCompanyProfile.AgingBucketFor(30).Should().Be("0-30 天");
        DemoCompanyProfile.AgingBucketFor(31).Should().Be("31-60 天");
        DemoCompanyProfile.AgingBucketFor(60).Should().Be("31-60 天");
        DemoCompanyProfile.AgingBucketFor(61).Should().Be("61-90 天");
        DemoCompanyProfile.AgingBucketFor(90).Should().Be("61-90 天");
        DemoCompanyProfile.AgingBucketFor(91).Should().Be("90 天以上");

        DemoCompanyProfile.PaymentPlanBucketFor(-1).Should().Be("已逾期");
        DemoCompanyProfile.PaymentPlanBucketFor(0).Should().Be("7 天内");
        DemoCompanyProfile.PaymentPlanBucketFor(7).Should().Be("7 天内");
        DemoCompanyProfile.PaymentPlanBucketFor(8).Should().Be("8-30 天");
        DemoCompanyProfile.PaymentPlanBucketFor(31).Should().Be("31-90 天");
        DemoCompanyProfile.PaymentPlanBucketFor(91).Should().Be("90 天以上");
    }

    [Fact]
    public async Task ArAging_UsesOutstandingBalanceAndBucketBoundaries()
    {
        var (db, svc) = NewDb();
        using var _ = db;
        var asOf = new DateTime(2026, 12, 31);

        db.ArInvoices.AddRange(
            Ar("AR-00", 1000m, 1000m, asOf.AddDays(-5), asOf.AddDays(10), "closed"), // 已结清不计
            Ar("AR-30", 1000m, 400m, asOf.AddDays(-30), asOf.AddDays(-1)),            // 600 / 0-30 / 逾期
            Ar("AR-31", 2000m, 500m, asOf.AddDays(-31), asOf.AddDays(20)),            // 1500 / 31-60 / 未逾期
            Ar("AR-90", 3000m, 1000m, asOf.AddDays(-90), asOf.AddDays(30)),           // 2000 / 61-90
            Ar("AR-91", 5000m, 1000m, asOf.AddDays(-91), asOf.AddDays(60)),           // 4000 / 90+
            Ar("AR-FUTURE", 800m, 0m, asOf.AddDays(10), asOf.AddDays(40), "open"));   // 未到期归首桶
        await db.SaveChangesAsync();

        var report = await svc.GetArAsync(asOf);

        report.InvoiceCount.Should().Be(5);
        report.TotalOutstanding.Should().Be(600 + 1500 + 2000 + 4000 + 800);
        report.OverdueAmount.Should().Be(600); // 仅 AR-30 的 DueDate 早于基准日
        report.OverdueCount.Should().Be(1);

        var bucket = (string label) => report.Buckets.Single(b => b.Label == label);
        bucket("0-30 天").Amount.Should().Be(600 + 800); // 未到期 800 归首桶
        bucket("31-60 天").Amount.Should().Be(1500);
        bucket("61-90 天").Amount.Should().Be(2000);
        bucket("90 天以上").Amount.Should().Be(4000);

        report.Buckets.Sum(b => b.Amount).Should().Be(report.TotalOutstanding);
        report.Buckets.Sum(b => b.Count).Should().Be(report.InvoiceCount);
        report.Items.Should().BeInDescendingOrder(x => x.Outstanding);
        report.Items.Single(i => i.InvoiceNo == "AR-FUTURE").AgingDays.Should().Be(0);
    }

    [Fact]
    public async Task ApAging_UsesPaidBalanceAndExcludesClosed()
    {
        var (db, svc) = NewDb();
        using var _ = db;
        var asOf = new DateTime(2026, 12, 31);

        db.ApInvoices.AddRange(
            Ap("AP-CLOSED", 9000m, 9000m, asOf.AddDays(-100), asOf.AddDays(-80), "closed"),
            Ap("AP-VOID", 9000m, 0m, asOf.AddDays(-100), asOf.AddDays(-80), "void"),
            Ap("AP-OPEN", 1000m, 250m, asOf.AddDays(-10), asOf.AddDays(-2)));
        await db.SaveChangesAsync();

        var report = await svc.GetApAsync(asOf);

        report.InvoiceCount.Should().Be(1);
        report.TotalOutstanding.Should().Be(750m);
        report.OverdueAmount.Should().Be(750m);
        report.Items.Single().InvoiceNo.Should().Be("AP-OPEN");
        report.Items.Single().Counterparty.Should().Be("供应商-AP-OPEN");
    }

    [Fact]
    public async Task PaymentPlan_BucketsByDueDateAndSkipsSettled()
    {
        var (db, svc) = NewDb();
        using var _ = db;
        var asOf = new DateTime(2026, 12, 31);

        db.ApInvoices.AddRange(
            Ap("PL-OVERDUE", 1000m, 200m, asOf.AddDays(-40), asOf.AddDays(-3)),   // 800 逾期
            Ap("PL-7D", 2000m, 0m, asOf.AddDays(-1), asOf.AddDays(5)),            // 2000 / 7 天内
            Ap("PL-30D", 3000m, 1000m, asOf.AddDays(-2), asOf.AddDays(20)),       // 2000 / 8-30
            Ap("PL-90D", 4000m, 0m, asOf.AddDays(-3), asOf.AddDays(60)),          // 4000 / 31-90
            Ap("PL-LONG", 5000m, 0m, asOf.AddDays(-4), asOf.AddDays(120)),        // 5000 / 90+
            Ap("PL-PAID", 6000m, 0m, asOf.AddDays(-5), asOf.AddDays(3), "closed"));
        await db.SaveChangesAsync();

        var plan = await svc.GetApPaymentPlanAsync(asOf);

        plan.TotalPlanned.Should().Be(800 + 2000 + 2000 + 4000 + 5000);
        var bucket = (string label) => plan.Buckets.Single(b => b.Label == label);
        bucket("已逾期").Amount.Should().Be(800);
        bucket("7 天内").Amount.Should().Be(2000);
        bucket("8-30 天").Amount.Should().Be(2000);
        bucket("31-90 天").Amount.Should().Be(4000);
        bucket("90 天以上").Amount.Should().Be(5000);
        plan.Buckets.Sum(b => b.Amount).Should().Be(plan.TotalPlanned);
    }

    [Fact]
    public async Task Aging_OnSeededDemoData_MatchesInvoiceBalances()
    {
        var conn = new SqliteConnection($"Data Source=fin_aging_seed_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        var opt = new DbContextOptionsBuilder<FinDbContext>().UseSqlite(conn).Options;
        using var db = new FinDbContext(opt);
        db.Database.EnsureCreated();
        FinDbSeeder.Seed(db);

        var svc = new AgingService(db);
        var asOf = new DateTime(2027, 2, 1);
        var ar = await svc.GetArAsync(asOf);
        var ap = await svc.GetApAsync(asOf);

        ar.TotalOutstanding.Should().Be(
            Math.Round(await db.ArInvoices.SumAsync(i => i.Amount - i.ReceivedAmount), 2));
        ap.TotalOutstanding.Should().Be(
            Math.Round(await db.ApInvoices.SumAsync(i => i.Amount - i.PaidAmount), 2));
        ar.TotalOutstanding.Should().BeGreaterThan(0); // 郭志业定金 3 万后仍欠 4 千
        ap.TotalOutstanding.Should().BeGreaterThan(0); // 2 张部分付款的应付
    }
}
