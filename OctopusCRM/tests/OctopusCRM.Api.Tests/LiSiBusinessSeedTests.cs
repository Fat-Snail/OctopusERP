using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Tests;

/// <summary>
/// 业务员李四名下三笔真实业务种子校验：客户/联系人/合同/定金/询盘/周期提醒。
/// 验证契约落地、跨表外键链完整（Contract→Quote→Inquiry→Customer）、幂等。
/// </summary>
public class LiSiBusinessSeedTests
{
    private static SqliteConnection NewDb(out CrmDbContext db)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(conn).Options;
        db = new CrmDbContext(options);
        db.Database.EnsureCreated();
        return conn;
    }

    [Fact]
    public void SeedLiSiBusiness_PlantsThreeCustomersWithContacts()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.SeedLiSiBusiness(db);

        db.Customers.Count(c => c.CustomerCode.StartsWith("CUS-LS-"))
            .Should().Be(DemoCompanyProfile.LiSiCustomers.Length);

        foreach (var (code, name, source, contact, phone, _) in DemoCompanyProfile.LiSiCustomers)
        {
            var c = db.Customers.Single(x => x.CustomerCode == code);
            c.CustomerName.Should().Be(name);
            c.SourceChannel.Should().Be(source);
            c.CreatedBy.Should().Be(DemoCompanyProfile.SalesRepLiSiUserId);
            db.Contacts.Any(x => x.CustomerId == c.CustomerId && x.Name == contact && x.Phone == phone)
                .Should().BeTrue($"{code} 应有联系人 {contact}/{phone}");
        }
    }

    [Fact]
    public void SeedLiSiBusiness_PlantsCustomContractWithDeposit()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.SeedLiSiBusiness(db);

        var spec = new DemoCompanyProfile.CustomOrderSpec();
        var contract = db.Contracts.Include(x => x.Items).Single(x => x.ContractCode == DemoCompanyProfile.BizDocs.CustomContractCode);
        contract.CustomerId.Should().Be(db.Customers.Single(c => c.CustomerCode == spec.CustomerCode).CustomerId);
        contract.DeliveryDate.Should().Be(DateTime.Parse(spec.DeliveryDate));
        contract.TotalAmount.Should().Be(DemoCompanyProfile.RequireProduct(spec.SkuCode).Price * spec.Quantity);

        var item = contract.Items.Single();
        item.Quantity.Should().Be(spec.Quantity);
        item.PlmProductId.Should().Be(DemoCompanyProfile.ProductIdFor(spec.SkuCode));

        var deposit = db.Payments.Single(x => x.BankReference == DemoCompanyProfile.BizDocs.DepositCode);
        deposit.Amount.Should().Be(spec.DepositAmount);
        deposit.ContractId.Should().Be(contract.ContractId);
        deposit.PaymentType.Should().Be(DemoCompanyProfile.PaymentTypes.Deposit);

        // 外键链完整：合同引用的 Quote 存在，Quote 引用的 Inquiry 存在
        db.Quotes.Any(q => q.QuoteId == contract.QuoteId).Should().BeTrue();
        var quote = db.Quotes.Single(q => q.QuoteId == contract.QuoteId);
        db.Inquiries.Any(i => i.InquiryId == quote.InquiryId).Should().BeTrue();
    }

    [Fact]
    public void SeedLiSiBusiness_PlantsInquiryAndSubscriptionWithReminders()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.SeedLiSiBusiness(db);

        // 林美轩询盘
        var inqSpec = new DemoCompanyProfile.InquirySpec();
        var inquiry = db.Inquiries.Include(x => x.Items).Single(x => x.InquiryCode == DemoCompanyProfile.BizDocs.InquiryCode);
        inquiry.CustomerId.Should().Be(db.Customers.Single(c => c.CustomerCode == inqSpec.CustomerCode).CustomerId);
        inquiry.AssignedTo.Should().Be(DemoCompanyProfile.SalesRepLiSiUserId);
        inquiry.Items.Single().ProductName.Should().Be(inqSpec.ProductName);

        // 李百诚月度框架合同：两条明细
        var sub = db.Contracts.Include(x => x.Items).Single(x => x.ContractCode == DemoCompanyProfile.BizDocs.SubscriptionContractCode);
        sub.Items.Count.Should().Be(DemoCompanyProfile.MonthlyOrderSkus.Length);
        foreach (var sku in DemoCompanyProfile.MonthlyOrderSkus)
            sub.Items.Any(i => i.PlmProductId == DemoCompanyProfile.ProductIdFor(sku)).Should().BeTrue();

        // 两条每月23日缺货提醒，归属李四
        var reminders = db.FollowUpReminders.ToList();
        reminders.Count.Should().Be(DemoCompanyProfile.MonthlyOrderSkus.Length);
        reminders.Should().OnlyContain(r => r.DayOfMonth == DemoCompanyProfile.RestockReminderDayOfMonth
                                         && r.AssignedTo == DemoCompanyProfile.SalesRepLiSiUserId
                                         && r.Action == DemoCompanyProfile.RestockReminderAction);
        reminders.Select(r => r.SkuCode).Should().BeEquivalentTo(DemoCompanyProfile.MonthlyOrderSkus);
    }

    [Fact]
    public void SeedLiSiBusiness_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.SeedLiSiBusiness(db);
        CrmDbSeeder.SeedLiSiBusiness(db); // 再跑一次

        db.Customers.Count(c => c.CustomerCode.StartsWith("CUS-LS-")).Should().Be(DemoCompanyProfile.LiSiCustomers.Length);
        db.Contracts.Count(c => c.ContractCode.StartsWith("HT-LS-")).Should().Be(2);
        db.Inquiries.Count(i => i.InquiryCode == DemoCompanyProfile.BizDocs.InquiryCode).Should().Be(1);
        db.Payments.Count(p => p.BankReference == DemoCompanyProfile.BizDocs.DepositCode).Should().Be(1);
        db.FollowUpReminders.Count().Should().Be(DemoCompanyProfile.MonthlyOrderSkus.Length);
        // 配套的 INQ-LS-C1/C3 与 QUO-LS-C1/C3 各只有一条
        db.Inquiries.Count(i => i.InquiryCode == "INQ-LS-C1" || i.InquiryCode == "INQ-LS-C3").Should().Be(2);
        db.Quotes.Count(q => q.QuoteCode == "QUO-LS-C1" || q.QuoteCode == "QUO-LS-C3").Should().Be(2);
    }

    [Fact]
    public void PaymentTypes_SeedDeposit_AndBackfillLegacyRows_Idempotently()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.Seed(db);

        db.Payments.Single(p => p.BankReference == DemoCompanyProfile.BizDocs.DepositCode)
            .PaymentType.Should().Be(DemoCompanyProfile.PaymentTypes.Deposit);
        // 历史回款：全额收款 → full；首付 90% / 待审批余款 → balance
        db.Payments.Single(p => p.BankReference == "TXN-HIST-001").PaymentType.Should().Be(DemoCompanyProfile.PaymentTypes.Full);
        db.Payments.Single(p => p.BankReference == "TXN-HIST-005").PaymentType.Should().Be(DemoCompanyProfile.PaymentTypes.Balance);
        db.Payments.Should().Contain(p => p.Remark != null && p.Remark.Contains("余款")
            && p.PaymentType == DemoCompanyProfile.PaymentTypes.Balance);

        // 模拟旧库存量列默认成 full：回填后定金回复 deposit
        foreach (var p in db.Payments.ToList()) p.PaymentType = DemoCompanyProfile.PaymentTypes.Full;
        db.SaveChanges();
        CrmDbSeeder.BackfillPaymentTypes(db);

        db.Payments.Single(p => p.BankReference == DemoCompanyProfile.BizDocs.DepositCode)
            .PaymentType.Should().Be(DemoCompanyProfile.PaymentTypes.Deposit);
        db.Payments.Single(p => p.BankReference == "TXN-HIST-005")
            .PaymentType.Should().Be(DemoCompanyProfile.PaymentTypes.Balance);

        // 幂等
        var before = db.Payments.Count();
        CrmDbSeeder.BackfillPaymentTypes(db);
        db.Payments.Should().HaveCount(before);
    }
}
