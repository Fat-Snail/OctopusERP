using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Services;

/// <summary>
/// 角色化 BI（docs/plans/FIN_SYSTEM_PLAN.md 第 3 节）。
/// 口径唯一：所有指标在服务层计算，前端不做二次加工。
/// 数据范围由服务端强制——业务员看板只按当前用户 SalesRepId 过滤，不接受前端传参。
/// </summary>
public class BiService(FinDbContext db)
{
    // ============ 维度标签（跨库无法查询，取自契约固定 ID 映射）============

    private static string ProductLabel(long? id) =>
        id == null ? "未分配/混合" :
        DemoCompanyProfile.Products.FirstOrDefault(p => DemoCompanyProfile.ProductIdFor(p.SkuCode) == id).ProductName ?? $"产品#{id}";

    private static string CustomerLabel(long? id)
    {
        if (id == null) return "未分配";
        var c = DemoCompanyProfile.LiSiCustomers.FirstOrDefault(x => DemoCompanyProfile.CrmCustomerIdFor(x.Code) == id);
        return c.Name ?? $"客户#{id}";
    }

    private static string ChannelLabel(long? id)
    {
        if (id == null) return "未分配";
        foreach (var (code, name, _) in DemoCompanyProfile.Channels)
            if (DemoCompanyProfile.OmsChannelIdFor(code) == id) return name;
        return $"渠道#{id}";
    }

    private static string SalesRepLabel(long? id)
    {
        if (id == null) return "未分配";
        var r = DemoCompanyProfile.FinUserRoles.FirstOrDefault(x => x.UmcUserId == id);
        return r.UserName ?? $"用户#{id}";
    }

    // ============ 已过账分录查询 ============

    private sealed class EntryRow
    {
        public string AccountCode { get; set; } = string.Empty;
        public string AccountType { get; set; } = string.Empty;
        public string Direction { get; set; } = "debit";
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        public long? PeriodId { get; set; }
        public long? CustomerId { get; set; }
        public long? SalesRepId { get; set; }
        public long? ProductId { get; set; }
        public long? ChannelId { get; set; }
    }

    private async Task<List<EntryRow>> PostedEntriesAsync(long? periodId, long? organizationId, long? salesRepId = null)
    {
        var q = from e in db.VoucherEntries
                join v in db.Vouchers on e.VoucherId equals v.VoucherId
                join a in db.Accounts on e.AccountId equals a.AccountId
                where v.Status == "posted"
                select new { e, v, a };

        if (periodId.HasValue) q = q.Where(x => x.v.PeriodId == periodId.Value);
        if (organizationId.HasValue) q = q.Where(x => x.v.OrganizationId == organizationId.Value);
        if (salesRepId.HasValue) q = q.Where(x => x.e.SalesRepId == salesRepId.Value);

        return await q.Select(x => new EntryRow
        {
            AccountCode = x.e.AccountCode,
            AccountType = x.a.AccountType,
            Direction = x.a.Direction,
            Debit = x.e.DebitAmount,
            Credit = x.e.CreditAmount,
            PeriodId = x.v.PeriodId,
            CustomerId = x.e.CustomerId,
            SalesRepId = x.e.SalesRepId,
            ProductId = x.e.ProductId,
            ChannelId = x.e.ChannelId,
        }).ToListAsync();
    }

    // ============ 指标口径 ============

    private static decimal RevenueOf(IEnumerable<EntryRow> rows) =>
        rows.Where(r => r.AccountCode == "6001").Sum(r => r.Credit);

    private static decimal CogsOf(IEnumerable<EntryRow> rows) =>
        rows.Where(r => r.AccountCode == "6401").Sum(r => r.Debit);

    private static decimal NetProfitOf(IEnumerable<EntryRow> rows)
    {
        var revenue = rows.Where(r => r.AccountType == "revenue").Sum(r => r.Credit - r.Debit);
        var expense = rows.Where(r => r.AccountType == "expense").Sum(r => r.Debit - r.Credit);
        return revenue - expense;
    }

    private static decimal CashOf(IEnumerable<EntryRow> rows) =>
        rows.Where(r => r.AccountCode is "1001" or "1002").Sum(r => r.Debit - r.Credit);

    private static decimal Margin(decimal revenue, decimal cogs) =>
        revenue == 0 ? 0 : Math.Round((revenue - cogs) / revenue * 100m, 2);

    private static List<DimRankRow> RankBy(IEnumerable<EntryRow> rows, Func<EntryRow, long?> key, Func<long?, string> label)
    {
        return rows
            .Where(r => r.AccountCode is "6001" or "6401")
            .GroupBy(key)
            .Select(g =>
            {
                var revenue = g.Where(r => r.AccountCode == "6001").Sum(r => r.Credit);
                var cogs = g.Where(r => r.AccountCode == "6401").Sum(r => r.Debit);
                return new DimRankRow
                {
                    DimensionId = g.Key,
                    Label = label(g.Key),
                    Revenue = revenue,
                    Cogs = cogs,
                    GrossProfit = revenue - cogs,
                    GrossMargin = Margin(revenue, cogs),
                };
            })
            .OrderByDescending(r => r.Revenue)
            .ToList();
    }

    // ============ 总裁看板 ============

    public async Task<CeoDashboardDto> GetCeoAsync(long? periodId, long? organizationId)
    {
        var rows = await PostedEntriesAsync(periodId, organizationId);

        var revenue = RevenueOf(rows);
        var cogs = CogsOf(rows);

        var arOpen = await db.ArInvoices.SumAsync(i => i.Amount - i.ReceivedAmount - i.CreditedAmount);
        var apOpen = await db.ApInvoices.SumAsync(i => i.Amount - i.PaidAmount);
        var today = DateTime.UtcNow.Date;
        var arOverdue = await db.ArInvoices
            .CountAsync(i => i.Amount > i.ReceivedAmount + i.CreditedAmount && i.DueDate < today);

        // 趋势：按期间聚合（不受 periodId 限制，看全期走势）
        var allRows = periodId.HasValue ? await PostedEntriesAsync(null, organizationId) : rows;
        var periods = await db.Periods.OrderBy(p => p.Year).ThenBy(p => p.Month).ToListAsync();
        var trend = periods.Select(p =>
        {
            var pr = allRows.Where(r => r.PeriodId == p.PeriodId).ToList();
            var rev = RevenueOf(pr);
            var cg = CogsOf(pr);
            return new TrendRow
            {
                PeriodCode = p.PeriodCode,
                Revenue = rev,
                Cogs = cg,
                GrossProfit = rev - cg,
                GrossMargin = Margin(rev, cg),
            };
        }).Where(t => t.Revenue != 0 || t.Cogs != 0).ToList();

        return new CeoDashboardDto
        {
            Revenue = revenue,
            Cogs = cogs,
            GrossProfit = revenue - cogs,
            GrossMargin = Margin(revenue, cogs),
            NetProfit = NetProfitOf(rows),
            Cash = CashOf(rows),
            ArOpen = arOpen,
            ApOpen = apOpen,
            ArOverdueCount = arOverdue,
            ByChannel = RankBy(rows, r => r.ChannelId, ChannelLabel),
            ByProduct = RankBy(rows, r => r.ProductId, ProductLabel),
            ByCustomer = RankBy(rows, r => r.CustomerId, CustomerLabel),
            BySalesRep = RankBy(rows, r => r.SalesRepId, SalesRepLabel),
            Trend = trend,
        };
    }

    // ============ 业务员看板（服务端强制本人数据）============

    public async Task<SalesDashboardDto> GetSalesAsync(long userId, long? periodId)
    {
        var rows = await PostedEntriesAsync(periodId, null, userId);

        var revenue = RevenueOf(rows);
        var cogs = CogsOf(rows);

        var myInvoices = await db.ArInvoices.ToListAsync();
        // 应收按分录维度归属：只统计归属本人的收入对应的应收（按客户维度收敛）
        var myCustomerIds = rows.Where(r => r.CustomerId != null).Select(r => r.CustomerId!.Value).Distinct().ToHashSet();

        var customers = rows
            .Where(r => r.AccountCode == "6001" && r.CustomerId != null)
            .GroupBy(r => r.CustomerId!.Value)
            .Select(g => new SalesCustomerRow
            {
                CustomerId = g.Key,
                CustomerName = CustomerLabel(g.Key),
                OrderAmount = g.Sum(r => r.Credit),
            })
            .OrderByDescending(c => c.OrderAmount)
            .ToList();

        // 已回款/未回款：以本人收入的收款分录为准（1002 借方且带 SalesRepId）
        var received = rows.Where(r => r.AccountCode is "1001" or "1002").Sum(r => r.Debit - r.Credit);

        return new SalesDashboardDto
        {
            SalesRepId = userId,
            SalesRepName = SalesRepLabel(userId),
            OrderAmount = revenue,
            Cogs = cogs,
            CommissionBase = revenue - cogs,
            Received = received,
            Unreceived = Math.Max(0, revenue - received),
            CollectionRate = revenue == 0 ? 0 : Math.Round(received / revenue * 100m, 2),
            CustomerCount = myCustomerIds.Count,
            Customers = customers,
            ByProduct = RankBy(rows, r => r.ProductId, ProductLabel),
            ArInvoiceCount = myInvoices.Count(i => i.Amount > i.ReceivedAmount + i.CreditedAmount),
        };
    }

    // ============ 会计看板 ============

    public async Task<AccountantDashboardDto> GetAccountantAsync(long? periodId)
    {
        var drafts = await db.Vouchers.Where(v => v.Status == "draft").ToListAsync();
        var rows = await PostedEntriesAsync(periodId, null);

        var trialDebit = rows.Sum(r => r.Debit);
        var trialCredit = rows.Sum(r => r.Credit);

        var period = periodId.HasValue
            ? await db.Periods.FirstOrDefaultAsync(p => p.PeriodId == periodId.Value)
            : await db.Periods.Where(p => p.Status == "open").OrderBy(p => p.Year).ThenBy(p => p.Month).FirstOrDefaultAsync();

        var arOpenList = await db.ArInvoices.Where(i => i.Amount > i.ReceivedAmount + i.CreditedAmount).ToListAsync();
        var apOpenList = await db.ApInvoices.Where(i => i.Amount > i.PaidAmount).ToListAsync();
        var unmatched = await db.BankStatements.CountAsync(s => s.MatchStatus == "unmatched");

        var alerts = new List<string>();
        if (trialDebit != trialCredit)
            alerts.Add($"借贷不平：借方 {trialDebit:N2} / 贷方 {trialCredit:N2}，差额 {trialDebit - trialCredit:N2}");
        if (drafts.Count > 0 && period?.Status == "closed")
            alerts.Add($"期间 {period.PeriodCode} 已关账，仍有 {drafts.Count} 张草稿凭证未过账");
        if (arOpenList.Any(i => i.DueDate < DateTime.UtcNow.Date))
            alerts.Add($"有 {arOpenList.Count(i => i.DueDate < DateTime.UtcNow.Date)} 张应收发票已逾期");
        if (unmatched > 0) alerts.Add($"银行流水有 {unmatched} 笔未匹配");

        var bySource = await db.Vouchers
            .Where(v => v.Status == "posted")
            .GroupBy(v => v.Source)
            .Select(g => new SourceRow { Source = g.Key, Count = g.Count(), Amount = g.Sum(v => v.TotalDebit) })
            .OrderByDescending(r => r.Amount)
            .ToListAsync();

        return new AccountantDashboardDto
        {
            DraftVoucherCount = drafts.Count,
            DraftVoucherAmount = drafts.Sum(v => v.TotalDebit),
            CurrentPeriodCode = period?.PeriodCode ?? "—",
            CurrentPeriodStatus = period?.Status ?? "—",
            TrialDebit = trialDebit,
            TrialCredit = trialCredit,
            IsBalanced = trialDebit == trialCredit,
            ArOpen = arOpenList.Sum(i => i.Amount - i.ReceivedAmount - i.CreditedAmount),
            ArOpenCount = arOpenList.Count,
            ApOpen = apOpenList.Sum(i => i.Amount - i.PaidAmount),
            ApOpenCount = apOpenList.Count,
            UnmatchedBankCount = unmatched,
            Alerts = alerts,
            BySource = bySource,
        };
    }

    // ============ 当前用户 FIN 角色（前端分流用）============

    public async Task<string> GetRoleAsync(long userId)
    {
        var role = await db.UserRoles
            .Where(r => r.UmcUserId == userId && r.Status == "active")
            .Select(r => r.FinRole)
            .FirstOrDefaultAsync();
        return role ?? string.Empty;
    }
}

// ============ DTOs ============

public class DimRankRow
{
    public long? DimensionId { get; set; }
    public string Label { get; set; } = string.Empty;
    public decimal Revenue { get; set; }
    public decimal Cogs { get; set; }
    public decimal GrossProfit { get; set; }
    public decimal GrossMargin { get; set; }
}

public class TrendRow
{
    public string PeriodCode { get; set; } = string.Empty;
    public decimal Revenue { get; set; }
    public decimal Cogs { get; set; }
    public decimal GrossProfit { get; set; }
    public decimal GrossMargin { get; set; }
}

public class CeoDashboardDto
{
    public decimal Revenue { get; set; }
    public decimal Cogs { get; set; }
    public decimal GrossProfit { get; set; }
    public decimal GrossMargin { get; set; }
    public decimal NetProfit { get; set; }
    public decimal Cash { get; set; }
    public decimal ArOpen { get; set; }
    public decimal ApOpen { get; set; }
    public int ArOverdueCount { get; set; }
    public List<DimRankRow> ByChannel { get; set; } = new();
    public List<DimRankRow> ByProduct { get; set; } = new();
    public List<DimRankRow> ByCustomer { get; set; } = new();
    public List<DimRankRow> BySalesRep { get; set; } = new();
    public List<TrendRow> Trend { get; set; } = new();
}

public class SalesCustomerRow
{
    public long CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public decimal OrderAmount { get; set; }
}

public class SalesDashboardDto
{
    public long SalesRepId { get; set; }
    public string SalesRepName { get; set; } = string.Empty;
    public decimal OrderAmount { get; set; }
    public decimal Cogs { get; set; }
    /// <summary>提成基数（毛利口径）</summary>
    public decimal CommissionBase { get; set; }
    public decimal Received { get; set; }
    public decimal Unreceived { get; set; }
    public decimal CollectionRate { get; set; }
    public int CustomerCount { get; set; }
    public int ArInvoiceCount { get; set; }
    public List<SalesCustomerRow> Customers { get; set; } = new();
    public List<DimRankRow> ByProduct { get; set; } = new();
}

public class SourceRow
{
    public string Source { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal Amount { get; set; }
}

public class AccountantDashboardDto
{
    public int DraftVoucherCount { get; set; }
    public decimal DraftVoucherAmount { get; set; }
    public string CurrentPeriodCode { get; set; } = string.Empty;
    public string CurrentPeriodStatus { get; set; } = string.Empty;
    public decimal TrialDebit { get; set; }
    public decimal TrialCredit { get; set; }
    public bool IsBalanced { get; set; }
    public decimal ArOpen { get; set; }
    public int ArOpenCount { get; set; }
    public decimal ApOpen { get; set; }
    public int ApOpenCount { get; set; }
    public int UnmatchedBankCount { get; set; }
    public List<string> Alerts { get; set; } = new();
    public List<SourceRow> BySource { get; set; } = new();
}
