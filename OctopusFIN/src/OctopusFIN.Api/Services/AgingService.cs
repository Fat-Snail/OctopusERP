using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Services;

/// <summary>账龄分桶汇总行。</summary>
public sealed record AgingBucketRow(string Label, decimal Amount, int Count);

/// <summary>账龄明细行（未结清发票）。</summary>
public sealed record AgingDetailRow(
    long InvoiceId, string InvoiceNo, string Counterparty, DateTime InvoiceDate,
    DateTime? DueDate, decimal Outstanding, int AgingDays, string Bucket, bool IsOverdue);

/// <summary>账龄报告：总额 + 逾期 + 分桶 + 明细。</summary>
public sealed record AgingReport(
    DateTime AsOf, decimal TotalOutstanding, int InvoiceCount,
    decimal OverdueAmount, int OverdueCount,
    IReadOnlyList<AgingBucketRow> Buckets, IReadOnlyList<AgingDetailRow> Items);

/// <summary>付款计划分桶汇总行。</summary>
public sealed record PaymentPlanBucketRow(string Label, decimal Amount, int Count);

/// <summary>付款计划报告：按到期日分桶的未来付款需求。</summary>
public sealed record PaymentPlanReport(
    DateTime AsOf, decimal TotalPlanned, IReadOnlyList<PaymentPlanBucketRow> Buckets);

/// <summary>
/// 应收/应付账龄分析与应付付款计划（FIN_SYSTEM_PLAN Phase 1 遗留项）。
/// 口径（写在服务层，前端不做二次计算）：
/// - 只统计未结清且未作废发票，余额 = 票面金额 - 已收/已付金额；closed/void 不进账龄；
/// - 账龄天数按发票日起算，未到期（负天数）归首桶；
/// - 逾期按到期日判定（DueDate &lt; AsOf），可与账龄桶不同；
/// - 付款计划按到期日起算，无到期日的发票以发票日为基准；
/// - 分桶标签与区间取自 DemoCompanyProfile 契约，单一真相源。
/// </summary>
public sealed class AgingService(FinDbContext db)
{
    private static readonly string[] ExcludedStatuses = ["closed", "void"];

    /// <summary>应收账龄。</summary>
    public async Task<AgingReport> GetArAsync(DateTime? asOf = null)
    {
        var baseDate = (asOf ?? DateTime.Today).Date;
        var invoices = await db.ArInvoices.AsNoTracking().ToListAsync();
        var details = invoices
            .Where(i => !ExcludedStatuses.Contains(i.Status, StringComparer.OrdinalIgnoreCase))
            .Select(i => new
            {
                i.InvoiceId, i.InvoiceNo, i.CustomerName, i.InvoiceDate, i.DueDate,
                Outstanding = Math.Round(i.Amount - i.ReceivedAmount - i.CreditedAmount, 2),
            })
            .Where(x => x.Outstanding > 0)
            .Select(x =>
            {
                var days = Math.Max(0, (baseDate - x.InvoiceDate.Date).Days);
                return new AgingDetailRow(
                    x.InvoiceId, x.InvoiceNo, x.CustomerName, x.InvoiceDate, x.DueDate,
                    x.Outstanding, days,
                    DemoCompanyProfile.AgingBucketFor(days),
                    x.DueDate.HasValue && x.DueDate.Value.Date < baseDate);
            })
            .OrderByDescending(x => x.Outstanding)
            .ToList();

        return BuildReport(baseDate, details);
    }

    /// <summary>应付账龄。</summary>
    public async Task<AgingReport> GetApAsync(DateTime? asOf = null)
    {
        var baseDate = (asOf ?? DateTime.Today).Date;
        var invoices = await db.ApInvoices.AsNoTracking().ToListAsync();
        var details = invoices
            .Where(i => !ExcludedStatuses.Contains(i.Status, StringComparer.OrdinalIgnoreCase))
            .Select(i => new
            {
                i.InvoiceId, i.InvoiceNo, i.SupplierName, i.InvoiceDate, i.DueDate,
                Outstanding = Math.Round(i.Amount - i.PaidAmount, 2),
            })
            .Where(x => x.Outstanding > 0)
            .Select(x =>
            {
                var days = Math.Max(0, (baseDate - x.InvoiceDate.Date).Days);
                return new AgingDetailRow(
                    x.InvoiceId, x.InvoiceNo, x.SupplierName, x.InvoiceDate, x.DueDate,
                    x.Outstanding, days,
                    DemoCompanyProfile.AgingBucketFor(days),
                    x.DueDate.HasValue && x.DueDate.Value.Date < baseDate);
            })
            .OrderByDescending(x => x.Outstanding)
            .ToList();

        return BuildReport(baseDate, details);
    }

    /// <summary>应付付款计划：按到期剩余天数分桶。</summary>
    public async Task<PaymentPlanReport> GetApPaymentPlanAsync(DateTime? asOf = null)
    {
        var baseDate = (asOf ?? DateTime.Today).Date;
        var invoices = await db.ApInvoices.AsNoTracking().ToListAsync();
        var items = invoices
            .Where(i => !ExcludedStatuses.Contains(i.Status, StringComparer.OrdinalIgnoreCase))
            .Select(i => new
            {
                Due = (i.DueDate ?? i.InvoiceDate).Date,
                Outstanding = Math.Round(i.Amount - i.PaidAmount, 2),
            })
            .Where(x => x.Outstanding > 0)
            .Select(x => new
            {
                x.Outstanding,
                DaysUntilDue = (x.Due - baseDate).Days,
            })
            .ToList();

        var buckets = DemoCompanyProfile.PaymentPlanBuckets
            .Select(b => new PaymentPlanBucketRow(
                b.Label,
                Math.Round(items.Where(x => x.DaysUntilDue >= b.MinDays && x.DaysUntilDue <= b.MaxDays)
                                .Sum(x => x.Outstanding), 2),
                items.Count(x => x.DaysUntilDue >= b.MinDays && x.DaysUntilDue <= b.MaxDays)))
            .ToList();

        return new PaymentPlanReport(baseDate, Math.Round(items.Sum(x => x.Outstanding), 2), buckets);
    }

    private static AgingReport BuildReport(DateTime baseDate, List<AgingDetailRow> details)
    {
        var buckets = DemoCompanyProfile.AgingBuckets
            .Select(b => new AgingBucketRow(
                b.Label,
                Math.Round(details.Where(d => d.Bucket == b.Label).Sum(d => d.Outstanding), 2),
                details.Count(d => d.Bucket == b.Label)))
            .ToList();

        return new AgingReport(
            baseDate,
            Math.Round(details.Sum(d => d.Outstanding), 2),
            details.Count,
            Math.Round(details.Where(d => d.IsOverdue).Sum(d => d.Outstanding), 2),
            details.Count(d => d.IsOverdue),
            buckets,
            details);
    }
}
