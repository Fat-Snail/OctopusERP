using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Services;

// ── 货款动向 DTO（YE-31）────────────────────────────────────────────

public sealed record PaymentMovementDeposit(
    string ReceiptNo, string InvoiceNo, string CustomerName, decimal Amount, DateTime ReceiptDate);

public sealed record PaymentMovementSettled(
    string InvoiceNo, string CustomerName, decimal Amount, DateTime SettledAt);

public sealed record PaymentMovementOutstanding(
    string InvoiceNo, string CustomerName, decimal Amount, decimal ReceivedAmount,
    decimal Outstanding, DateTime DueDate, string Status);

public sealed record PaymentMovementWindow(
    string Key, string Label, DateTime Start, DateTime End,
    decimal DealAmount, int DealCount, decimal ReceivedAmount, int ReceiptCount);

public class PaymentMovementDto
{
    public DateTime GeneratedAt { get; set; }
    public DateTime AsOfDate { get; set; }
    public bool ScopeAll { get; set; }
    public long SalesRepId { get; set; }
    /// <summary>已收定金合计（收款类型 = deposit）</summary>
    public decimal DepositAmount { get; set; }
    public int DepositCount { get; set; }
    public List<PaymentMovementDeposit> Deposits { get; set; } = new();
    /// <summary>已结单（应收发票状态 closed，即全额收清）</summary>
    public decimal SettledAmount { get; set; }
    public int SettledCount { get; set; }
    public List<PaymentMovementSettled> Settled { get; set; } = new();
    /// <summary>未收余额（应收发票未收清部分）</summary>
    public decimal OutstandingAmount { get; set; }
    public int OutstandingCount { get; set; }
    public List<PaymentMovementOutstanding> Outstanding { get; set; } = new();
    /// <summary>本月 / 本季度 / 半年 / 上年 四窗口成交量与回款</summary>
    public List<PaymentMovementWindow> Windows { get; set; } = new();
}

/// <summary>
/// 货款动向（YE-31）：有多少定金、多少已结单、还有多少未收，以及本月/本季度/半年/上年的成交量与回款。
///
/// 口径（单一事实源在 FIN 应收/收款）：
/// - 定金 = 收款单 PaymentType=deposit 的已收金额；
/// - 已结单 = 应收发票 Status=closed（已全额收清）的单数与金额，结清日取该发票最后一笔收款日；
/// - 未收余额 = 未收清发票的 Amount − ReceivedAmount；
/// - 成交量 = 应收发票金额，按发票日期（成交/开票日）落窗口；回款 = 收款单金额，按收款日期落窗口；
/// - 窗口区间由 <see cref="DemoCompanyProfile.SalesWindows"/> 定义（左闭右开）。
///
/// 数据范围：salesRepId 有值（>0）→ 仅该业务员名下应收（通过应收发票关联凭证分录 SalesRepId 归属），
/// 业务员之间严格隔离；null/0 → 全量（管理员视角，仅内部接口由 CRM 侧判定后传入）。
/// </summary>
public class PaymentMovementService(FinDbContext db, TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public async Task<PaymentMovementDto> GetAsync(long? salesRepId, DateTime? today = null, CancellationToken ct = default)
    {
        var asOf = (today ?? _time.GetUtcNow().UtcDateTime).Date;
        var scoped = salesRepId is > 0;
        var invoices = await ScopedInvoicesAsync(scoped ? salesRepId : null, ct);
        var invoiceById = invoices.ToDictionary(i => i.InvoiceId);
        var invoiceIds = invoiceById.Keys.ToHashSet();

        var receipts = await db.ArReceipts.AsNoTracking()
            .Where(r => invoiceIds.Contains(r.InvoiceId))
            .OrderByDescending(r => r.ReceiptDate).ThenBy(r => r.ReceiptId)
            .ToListAsync(ct);

        // ── 定金 ───────────────────────────────────────────────
        var deposits = receipts
            .Where(r => DemoCompanyProfile.PaymentTypes.Normalize(r.PaymentType) == DemoCompanyProfile.PaymentTypes.Deposit)
            .Select(r =>
            {
                var inv = invoiceById[r.InvoiceId];
                return new PaymentMovementDeposit(r.ReceiptNo, inv.InvoiceNo, inv.CustomerName, Round(r.Amount), r.ReceiptDate);
            })
            .ToList();

        // ── 已结单（全额收清）──────────────────────────────────
        var settledInvoices = invoices.Where(IsSettled).ToList();
        var settled = settledInvoices
            .Select(i =>
            {
                var lastReceipt = receipts.Where(r => r.InvoiceId == i.InvoiceId)
                    .Select(r => (DateTime?)r.ReceiptDate).Max();
                return new PaymentMovementSettled(i.InvoiceNo, i.CustomerName, Round(i.Amount), lastReceipt ?? i.InvoiceDate);
            })
            .OrderByDescending(s => s.SettledAt)
            .ToList();

        // ── 未收余额 ───────────────────────────────────────────
        var outstanding = invoices
            .Where(i => i.Amount > i.ReceivedAmount + i.CreditedAmount)
            .OrderBy(i => i.DueDate ?? i.InvoiceDate)
            .Select(i => new PaymentMovementOutstanding(
                i.InvoiceNo, i.CustomerName, Round(i.Amount), Round(i.ReceivedAmount),
                Round(i.Amount - i.ReceivedAmount - i.CreditedAmount), i.DueDate ?? i.InvoiceDate, i.Status))
            .ToList();

        // ── 四窗口成交量 / 回款 ────────────────────────────────
        var windows = new List<PaymentMovementWindow>();
        foreach (var spec in DemoCompanyProfile.SalesWindows.All)
        {
            var range = DemoCompanyProfile.SalesWindows.Resolve(spec.Key, asOf)!.Value;
            var deal = invoices.Where(i => i.InvoiceDate >= range.Start && i.InvoiceDate < range.End).ToList();
            var received = receipts.Where(r => r.ReceiptDate >= range.Start && r.ReceiptDate < range.End).ToList();
            windows.Add(new PaymentMovementWindow(
                spec.Key, spec.Label, range.Start, range.End,
                Round(deal.Sum(i => i.Amount)), deal.Count,
                Round(received.Sum(r => r.Amount)), received.Count));
        }

        return new PaymentMovementDto
        {
            GeneratedAt = DateTime.UtcNow,
            AsOfDate = asOf,
            ScopeAll = !scoped,
            SalesRepId = scoped ? salesRepId!.Value : 0L,
            DepositAmount = Round(deposits.Sum(d => d.Amount)),
            DepositCount = deposits.Count,
            Deposits = deposits,
            SettledAmount = Round(settledInvoices.Sum(i => i.Amount)),
            SettledCount = settledInvoices.Count,
            Settled = settled,
            OutstandingAmount = Round(outstanding.Sum(o => o.Outstanding)),
            OutstandingCount = outstanding.Count,
            Outstanding = outstanding,
            Windows = windows,
        };
    }

    private static bool IsSettled(FinArInvoice i) => i.Status == "closed" && i.Amount > 0;

    private static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>按业务员范围取应收发票（不含 void）；salesRepId=null 为全量。</summary>
    private async Task<List<FinArInvoice>> ScopedInvoicesAsync(long? salesRepId, CancellationToken ct)
    {
        var q = db.ArInvoices.AsNoTracking().Where(i => i.Status != "void");
        if (salesRepId is > 0)
        {
            var rep = salesRepId.Value;
            var ids = from i in db.ArInvoices
                      join v in db.Vouchers on i.VoucherId equals (long?)v.VoucherId
                      join e in db.VoucherEntries on v.VoucherId equals e.VoucherId
                      where e.SalesRepId == rep
                      select i.InvoiceId;
            q = q.Where(i => ids.Contains(i.InvoiceId));
        }
        return await q.OrderByDescending(i => i.InvoiceDate).ThenBy(i => i.InvoiceId).ToListAsync(ct);
    }
}
