using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusFIN.Api.Persistence;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Tests;

/// <summary>
/// YE-31 货款动向：定金 / 已结单 / 未收余额 + 本月/本季度/半年/上年成交量与回款，
/// 以及收款类型自愈与业务员范围隔离。
/// 演示基准日 2026-12-18；李四（SalesRepId=3）两笔应收：
/// 郭志业 AR-LS-001 34,000（收定金 30,000，未收 4,000）、李百诚 AR-LS-003 9,700（全款结清）。
/// </summary>
public class PaymentMovementTests : IClassFixture<FinTestFactory>
{
    private readonly FinTestFactory _factory;
    private static readonly DateTime Today = new(2026, 12, 18);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public PaymentMovementTests(FinTestFactory factory) => _factory = factory;

    private static (FinDbContext db, PaymentMovementService svc) NewDb()
    {
        var conn = new SqliteConnection($"Data Source=fin_pay_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        var opt = new DbContextOptionsBuilder<FinDbContext>().UseSqlite(conn).Options;
        var db = new FinDbContext(opt);
        db.Database.EnsureCreated();
        FinDbSeeder.Seed(db);
        return (db, new PaymentMovementService(db, new FixedTimeProvider(new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero))));
    }

    [Fact]
    public async Task LiSi_Movement_DepositSettledOutstanding_And_FourWindows()
    {
        var (db, svc) = NewDb();
        using var _ = db;

        var d = await svc.GetAsync(DemoCompanyProfile.SalesRepLiSiUserId, Today);

        d.ScopeAll.Should().BeFalse();
        d.SalesRepId.Should().Be(3);
        d.AsOfDate.Should().Be(Today);

        // 定金：郭志业 30,000 一笔
        d.DepositAmount.Should().Be(30000m);
        d.DepositCount.Should().Be(1);
        var dep = d.Deposits.Should().ContainSingle().Subject;
        dep.ReceiptNo.Should().Be("RCP-LS-001");
        dep.InvoiceNo.Should().Be("AR-LS-001");
        dep.CustomerName.Should().Contain("郭志业");
        dep.ReceiptDate.Should().Be(new DateTime(2026, 12, 16));

        // 已结单：李百诚 9,700 全额收清
        d.SettledAmount.Should().Be(9700m);
        d.SettledCount.Should().Be(1);
        var settled = d.Settled.Should().ContainSingle().Subject;
        settled.InvoiceNo.Should().Be("AR-LS-003");
        settled.CustomerName.Should().Contain("李百诚");
        settled.SettledAt.Should().Be(new DateTime(2026, 12, 1));

        // 未收：郭志业还差 4,000
        d.OutstandingAmount.Should().Be(4000m);
        d.OutstandingCount.Should().Be(1);
        var open = d.Outstanding.Should().ContainSingle().Subject;
        open.InvoiceNo.Should().Be("AR-LS-001");
        open.Amount.Should().Be(34000m);
        open.ReceivedAmount.Should().Be(30000m);
        open.Outstanding.Should().Be(4000m);
        open.Status.Should().Be("partial");

        // 四窗口：本月/本季度/半年 = 43,700（2 单）、回款 39,700（2 笔）；上年 2025 = 0
        d.Windows.Select(w => w.Key).Should().Equal("month", "quarter", "halfyear", "lastyear");
        d.Windows.Select(w => w.Label).Should().Equal("本月", "本季度", "半年", "上年");
        foreach (var key in new[] { "month", "quarter", "halfyear" })
        {
            var w = d.Windows.Single(x => x.Key == key);
            w.DealAmount.Should().Be(43700m, key);
            w.DealCount.Should().Be(2, key);
            w.ReceivedAmount.Should().Be(39700m, key);
            w.ReceiptCount.Should().Be(2, key);
        }
        d.Windows.Single(w => w.Key == "month").Start.Should().Be(new DateTime(2026, 12, 1));
        d.Windows.Single(w => w.Key == "month").End.Should().Be(new DateTime(2027, 1, 1));
        d.Windows.Single(w => w.Key == "quarter").Start.Should().Be(new DateTime(2026, 10, 1));
        d.Windows.Single(w => w.Key == "halfyear").Start.Should().Be(new DateTime(2026, 7, 1));
        d.Windows.Single(w => w.Key == "lastyear").Start.Should().Be(new DateTime(2025, 1, 1));
        d.Windows.Single(w => w.Key == "lastyear").End.Should().Be(new DateTime(2026, 1, 1));
        var lastYear = d.Windows.Single(w => w.Key == "lastyear");
        lastYear.DealAmount.Should().Be(0m);
        lastYear.DealCount.Should().Be(0);
        lastYear.ReceivedAmount.Should().Be(0m);
    }

    [Fact]
    public async Task Scope_IsolatesSalesReps_And_AdminSeesAll()
    {
        var (db, svc) = NewDb();
        using var _ = db;

        // 追加一位业务员（99）名下的应收 50,000：已结清，发票日 2026-12-10
        var p12 = db.Periods.Single(p => p.Year == 2026 && p.Month == 12);
        var voucher = new FinVoucher
        {
            VoucherNo = "AR-OTHER-99", PeriodId = p12.PeriodId,
            VoucherDate = new DateTime(2026, 12, 10), VoucherType = "normal",
            Summary = "其他业务员销售", TotalDebit = 50000m, TotalCredit = 50000m,
            Status = "posted", Source = "crm-ar", SourceRef = "AR-OTHER-99",
            CreatedBy = 99, CreatedAt = DateTime.UtcNow, PostedAt = DateTime.UtcNow,
        };
        db.Vouchers.Add(voucher);
        db.SaveChanges();
        db.VoucherEntries.AddRange(
            new FinVoucherEntry { VoucherId = voucher.VoucherId, LineOrder = 1, AccountId = 3, AccountCode = "1122", AccountName = "应收账款", Summary = "销售", DebitAmount = 50000m, CreditAmount = 0m, SalesRepId = 99 },
            new FinVoucherEntry { VoucherId = voucher.VoucherId, LineOrder = 2, AccountId = 11, AccountCode = "6001", AccountName = "主营业务收入", Summary = "销售", DebitAmount = 0m, CreditAmount = 50000m, SalesRepId = 99 });
        db.ArInvoices.Add(new FinArInvoice
        {
            InvoiceNo = "AR-OTHER-99", CustomerName = "其他客户", Amount = 50000m, ReceivedAmount = 50000m,
            Currency = "CNY", InvoiceDate = new DateTime(2026, 12, 10),
            DueDate = new DateTime(2027, 1, 9), Status = "closed", VoucherId = voucher.VoucherId,
            CreatedAt = DateTime.UtcNow,
        });
        db.SaveChanges();

        // 李四只看到自己的两笔，不含其他业务员
        var lisi = await svc.GetAsync(3, Today);
        lisi.DepositAmount.Should().Be(30000m);
        lisi.SettledAmount.Should().Be(9700m);
        lisi.Windows.Single(w => w.Key == "month").DealAmount.Should().Be(43700m);

        // 业务员 99 只看到自己那笔
        var other = await svc.GetAsync(99, Today);
        other.ScopeAll.Should().BeFalse();
        other.DepositAmount.Should().Be(0m);
        other.SettledAmount.Should().Be(50000m);
        other.SettledCount.Should().Be(1);
        other.DepositCount.Should().Be(0);
        other.OutstandingAmount.Should().Be(0m);
        other.Windows.Single(w => w.Key == "month").DealAmount.Should().Be(50000m);
        other.Windows.Single(w => w.Key == "month").ReceivedAmount.Should().Be(0m);

        // 未知业务员：全 0
        var none = await svc.GetAsync(99999, Today);
        none.DepositAmount.Should().Be(0m);
        none.SettledAmount.Should().Be(0m);
        none.Deposits.Should().BeEmpty();
        none.Windows.Should().OnlyContain(w => w.DealAmount == 0m && w.ReceivedAmount == 0m);

        // 管理员（null）：合并全量
        var all = await svc.GetAsync(null, Today);
        all.ScopeAll.Should().BeTrue();
        all.DepositAmount.Should().Be(30000m);
        all.SettledAmount.Should().Be(59700m);
        all.SettledCount.Should().Be(2);
        all.OutstandingAmount.Should().Be(4000m);
        all.Windows.Single(w => w.Key == "month").DealAmount.Should().Be(93700m);
        all.Windows.Single(w => w.Key == "month").DealCount.Should().Be(3);
        all.Windows.Single(w => w.Key == "month").ReceivedAmount.Should().Be(39700m);
    }

    [Fact]
    public void ReceiptTypes_AreSeeded_And_LegacyRowsSelfHeal()
    {
        var (db, _) = NewDb();
        using var _db = db;

        db.ArReceipts.Single(r => r.BankReference == "RCP-LS-001").PaymentType.Should().Be("deposit");
        db.ArReceipts.Single(r => r.BankReference == "RCP-LS-003").PaymentType.Should().Be("full");

        // 模拟旧库：所有收款列被默认成 full
        foreach (var r in db.ArReceipts.ToList()) r.PaymentType = "full";
        db.SaveChanges();

        FinDbSeeder.BackfillReceiptPaymentTypes(db);
        db.ArReceipts.Single(r => r.BankReference == "RCP-LS-001").PaymentType.Should().Be("deposit");
        db.ArReceipts.Single(r => r.BankReference == "RCP-LS-003").PaymentType.Should().Be("full");

        // 幂等：再跑一次种类与数量不变
        var before = db.ArReceipts.Count();
        FinDbSeeder.Seed(db);
        db.ArReceipts.Should().HaveCount(before);
        db.ArReceipts.Single(r => r.BankReference == "RCP-LS-001").PaymentType.Should().Be("deposit");
    }

    [Fact]
    public void WindowResolver_HandlesQuarterBoundariesAndHalfYear()
    {
        // 2026-12-18：Q4 = 10-01 ~ 01-01；半年 = 07-01 ~ 01-01
        DemoCompanyProfile.SalesWindows.Resolve("month", Today)
            .Should().Be((new DateTime(2026, 12, 1), new DateTime(2027, 1, 1)));
        DemoCompanyProfile.SalesWindows.Resolve("quarter", Today)
            .Should().Be((new DateTime(2026, 10, 1), new DateTime(2027, 1, 1)));
        DemoCompanyProfile.SalesWindows.Resolve("halfyear", Today)
            .Should().Be((new DateTime(2026, 7, 1), new DateTime(2027, 1, 1)));
        DemoCompanyProfile.SalesWindows.Resolve("lastyear", Today)
            .Should().Be((new DateTime(2025, 1, 1), new DateTime(2026, 1, 1)));

        // 跨季末（2 月）：Q1 = 01-01 ~ 04-01；半年 = 上年 09-01 ~ 今年 03-01
        var feb = new DateTime(2026, 2, 10);
        DemoCompanyProfile.SalesWindows.Resolve("quarter", feb)
            .Should().Be((new DateTime(2026, 1, 1), new DateTime(2026, 4, 1)));
        DemoCompanyProfile.SalesWindows.Resolve("halfyear", feb)
            .Should().Be((new DateTime(2025, 9, 1), new DateTime(2026, 3, 1)));
        DemoCompanyProfile.SalesWindows.Resolve("bogus", feb).Should().BeNull();
    }

    [Fact]
    public async Task InternalEndpoint_RequiresSecret_And_ScopesBySalesRep()
    {
        using var client = _factory.CreateClient();

        // 无密钥 → 401
        var noSecret = await client.GetAsync("/api/internal/payment-movement?salesRepId=3");
        noSecret.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 带内部密钥 + 李四 → 仅本人
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/internal/payment-movement?salesRepId=3");
        req.Headers.Add("X-Internal-Secret", "retail-internal-secret-dev");
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>();
        var data = doc!.RootElement.GetProperty("data");
        data.GetProperty("scopeAll").GetBoolean().Should().BeFalse();
        data.GetProperty("depositAmount").GetDecimal().Should().Be(30000m);
        data.GetProperty("settledAmount").GetDecimal().Should().Be(9700m);
        data.GetProperty("outstandingAmount").GetDecimal().Should().Be(4000m);
        data.GetProperty("windows").GetArrayLength().Should().Be(4);
        data.GetProperty("windows")[0].GetProperty("key").GetString().Should().Be("month");
        data.GetProperty("windows")[0].GetProperty("dealAmount").GetDecimal().Should().Be(43700m);

        // salesRepId=0 → 全量（管理员视角）
        var adminReq = new HttpRequestMessage(HttpMethod.Get, "/api/internal/payment-movement?salesRepId=0");
        adminReq.Headers.Add("X-Internal-Secret", "retail-internal-secret-dev");
        var adminDoc = await (await client.SendAsync(adminReq)).Content.ReadFromJsonAsync<JsonDocument>();
        adminDoc!.RootElement.GetProperty("data").GetProperty("scopeAll").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task PublicEndpoint_ForSalesRep_ReturnsOwnMovement()
    {
        using var client = _factory.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/bi/payment-movement");
        req.Headers.Add("X-Test-UserId", "3");
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>();
        var data = doc!.RootElement.GetProperty("data");
        data.GetProperty("salesRepId").GetInt64().Should().Be(3);
        data.GetProperty("depositAmount").GetDecimal().Should().Be(30000m);
        data.GetProperty("windows")[3].GetProperty("key").GetString().Should().Be("lastyear");
        data.GetProperty("windows")[3].GetProperty("dealAmount").GetDecimal().Should().Be(0m);
    }
}
