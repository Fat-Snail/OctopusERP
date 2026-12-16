using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusFIN.Api.Persistence;
using D = OctopusCommon.Seeding.DemoCompanyProfile.FinanceDocs;

namespace OctopusFIN.Api.Tests;

/// <summary>
/// 易潮玩李四销售应收 + 5 张采购应付的种子落库与幂等校验。
/// 用独立 in-memory SQLite，避免与共享 HTTP 测试库交叉污染。
/// </summary>
public class LiSiFinanceSeedTests
{
    private static FinDbContext NewDb()
    {
        var conn = new SqliteConnection($"Data Source=fin_lisi_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        var opt = new DbContextOptionsBuilder<FinDbContext>().UseSqlite(conn).Options;
        var db = new FinDbContext(opt);
        db.Database.EnsureCreated();
        FinDbSeeder.Seed(db);
        return db;
    }

    [Fact]
    public void Periods_2026Dec_And_2027Jan_AreOpen()
    {
        using var db = NewDb();
        var p12 = db.Periods.Single(p => p.Year == 2026 && p.Month == 12);
        var p01 = db.Periods.Single(p => p.Year == 2027 && p.Month == 1);
        p12.Status.Should().Be("open");
        p01.Status.Should().Be("open");
    }

    [Fact]
    public void SalesAr_GuoDeposit_And_LiPaid_AreSeeded()
    {
        using var db = NewDb();

        var guo = db.ArInvoices.Single(i => i.InvoiceNo == D.GuoArInvoice);
        guo.Amount.Should().Be(34000m);
        guo.ReceivedAmount.Should().Be(30000m);
        guo.Status.Should().Be("partial");
        guo.CrmContractId.Should().Be(DemoCompanyProfile.CrmContractIdFor(DemoCompanyProfile.BizDocs.CustomContractCode));

        var li = db.ArInvoices.Single(i => i.InvoiceNo == D.LiArInvoice);
        li.Amount.Should().Be(9700m);
        li.ReceivedAmount.Should().Be(9700m);
        li.Status.Should().Be("closed");

        db.ArReceipts.Should().ContainSingle(r => r.BankReference == D.GuoDepositReceipt);
        db.ArReceipts.Should().ContainSingle(r => r.BankReference == D.LiReceipt);
    }

    [Fact]
    public void PurchaseAp_AllInvoices_AreLinkedToMesPurchaseOrders()
    {
        using var db = NewDb();
        db.ApInvoices.Should().HaveCount(DemoCompanyProfile.Purchases.Length);
        foreach (var po in DemoCompanyProfile.Purchases)
        {
            var ap = db.ApInvoices.Single(i => i.MesPurchaseOrderId == DemoCompanyProfile.PurchaseIdFor(po.Code));
            ap.Amount.Should().Be(DemoCompanyProfile.PurchaseAmount(po));
            ap.InvoiceNo.Should().Be(DemoCompanyProfile.ApInvoiceNoFor(po.Code));
            db.ApPayments.Should().ContainSingle(p => p.InvoiceId == ap.InvoiceId);
        }
        // 3 张全额付款（PO-EY-003/005 为部分付款）演示 closed / partial 两种状态
        db.ApInvoices.Count(i => i.Status == "partial").Should().Be(2);
        db.ApInvoices.Count(i => i.Status == "closed").Should().Be(DemoCompanyProfile.Purchases.Length - 2);
    }

    [Fact]
    public void AllLiSiVouchers_AreBalanced()
    {
        using var db = NewDb();
        var lsVouchers = db.Vouchers.Where(v =>
            v.SourceRef != null &&
            (v.SourceRef.StartsWith("AR-LS") || v.SourceRef.StartsWith("RCP-LS") ||
             v.SourceRef.StartsWith("AP-EY") || v.SourceRef.StartsWith("PAY-AP-EY"))).ToList();

        lsVouchers.Should().NotBeEmpty();
        foreach (var v in lsVouchers)
        {
            v.TotalDebit.Should().Be(v.TotalCredit);
            v.TotalDebit.Should().BeGreaterThan(0);
            v.Status.Should().Be("posted");
        }
        // 2 应收 + 2 收款 + N 应付入库 + N 付款（每张采购单一对凭证）
        lsVouchers.Should().HaveCount(4 + DemoCompanyProfile.Purchases.Length * 2);
    }

    [Fact]
    public void Seed_IsIdempotent()
    {
        using var db = NewDb();
        var arBefore = db.ArInvoices.Count();
        var apBefore = db.ApInvoices.Count();
        var voucherBefore = db.Vouchers.Count();
        var receiptBefore = db.ArReceipts.Count();
        var paymentBefore = db.ApPayments.Count();

        FinDbSeeder.Seed(db); // 再跑一次

        db.ArInvoices.Should().HaveCount(arBefore);
        db.ApInvoices.Should().HaveCount(apBefore);
        db.Vouchers.Should().HaveCount(voucherBefore);
        db.ArReceipts.Should().HaveCount(receiptBefore);
        db.ApPayments.Should().HaveCount(paymentBefore);
    }
}
