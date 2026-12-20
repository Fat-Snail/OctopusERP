using Microsoft.EntityFrameworkCore;
using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Services;

public sealed record BudgetLineInput(string AccountCode, decimal BudgetAmount);
public sealed record SetBudgetInput(List<BudgetLineInput> Items);
public sealed record BudgetExecutionRow(
    string AccountCode, string AccountName, decimal BudgetAmount, decimal ActualAmount,
    decimal RemainingAmount, decimal UsageRate, bool Exceeded);
public sealed record BudgetExecutionResult(
    long PeriodId, string PeriodCode, string PeriodStatus,
    decimal TotalBudget, decimal TotalActual, IReadOnlyList<BudgetExecutionRow> Rows);

/// <summary>按期间、科目编制预算，并用已过账凭证（排除结转/作废）计算执行数。</summary>
public class BudgetService(FinDbContext db)
{
    /// <summary>过账前预算校验；仅校验有预算的费用科目，返回首个超支错误。</summary>
    public async Task<string?> CheckPostingAsync(FinVoucher voucher, CancellationToken ct = default)
    {
        if (voucher.VoucherType == "closing") return null;
        var budgets = await db.BudgetItems.AsNoTracking().Where(x => x.PeriodId == voucher.PeriodId)
            .ToDictionaryAsync(x => x.AccountId, ct);
        if (budgets.Count == 0) return null;
        var accountIds = budgets.Keys.ToList();
        var rows = await (
            from e in db.VoucherEntries.AsNoTracking()
            join v in db.Vouchers.AsNoTracking() on e.VoucherId equals v.VoucherId
            where v.PeriodId == voucher.PeriodId && v.Status == "posted" && v.VoucherType != "closing"
                  && accountIds.Contains(e.AccountId)
            select new { e.AccountId, e.DebitAmount, e.CreditAmount }).ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().Where(x => accountIds.Contains(x.AccountId))
            .ToDictionaryAsync(x => x.AccountId, ct);
        var actual = rows.GroupBy(x => x.AccountId).ToDictionary(g => g.Key, g => g.Sum(x => x.DebitAmount - x.CreditAmount));
        foreach (var group in voucher.Entries.GroupBy(x => x.AccountId))
        {
            if (!budgets.TryGetValue(group.Key, out var budget)) continue;
            if (accounts.GetValueOrDefault(group.Key)?.AccountType != "expense") continue;
            var delta = group.Sum(x => x.DebitAmount - x.CreditAmount);
            if (actual.GetValueOrDefault(group.Key) + delta > budget.BudgetAmount)
                return $"科目 {budget.AccountCode} {budget.AccountName} 超出预算：预算 {budget.BudgetAmount:F2}，已发生 {actual.GetValueOrDefault(group.Key):F2}，本次 {delta:F2}";
        }
        return null;
    }

    public async Task<(BudgetExecutionResult? Result, string? Error)> GetAsync(long periodId, CancellationToken ct = default)
    {
        var period = await db.Periods.AsNoTracking().FirstOrDefaultAsync(x => x.PeriodId == periodId, ct);
        if (period is null) return (null, "期间不存在");
        var budgets = await db.BudgetItems.AsNoTracking().Where(x => x.PeriodId == periodId)
            .OrderBy(x => x.AccountCode).ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(x => x.AccountId, ct);
        var entries = await (
            from e in db.VoucherEntries.AsNoTracking()
            join v in db.Vouchers.AsNoTracking() on e.VoucherId equals v.VoucherId
            where v.PeriodId == periodId && v.Status == "posted" && v.VoucherType != "closing"
            select new { e.AccountId, e.DebitAmount, e.CreditAmount }).ToListAsync(ct);
        var actual = entries.GroupBy(x => x.AccountId).ToDictionary(g => g.Key,
            g => new { Debit = g.Sum(x => x.DebitAmount), Credit = g.Sum(x => x.CreditAmount) });
        var rows = budgets.Select(b =>
        {
            accounts.TryGetValue(b.AccountId, out var acct);
            actual.TryGetValue(b.AccountId, out var sum);
            var amount = sum is null ? 0m
                : acct?.Direction == "credit" ? sum.Credit - sum.Debit : sum.Debit - sum.Credit;
            var remaining = b.BudgetAmount - amount;
            return new BudgetExecutionRow(b.AccountCode, b.AccountName, b.BudgetAmount, amount,
                remaining, b.BudgetAmount == 0 ? (amount == 0 ? 0m : 100m) : Math.Round(amount / b.BudgetAmount * 100m, 2),
                remaining < 0);
        }).ToList();
        return (new BudgetExecutionResult(periodId, period.PeriodCode, period.Status,
            rows.Sum(x => x.BudgetAmount), rows.Sum(x => x.ActualAmount), rows), null);
    }

    public async Task<(BudgetExecutionResult? Result, string? Error)> SetAsync(
        long periodId, SetBudgetInput input, long userId, CancellationToken ct = default)
    {
        var period = await db.Periods.FirstOrDefaultAsync(x => x.PeriodId == periodId, ct);
        if (period is null) return (null, "期间不存在");
        if (period.Status == "closed") return (null, "期间已关账，不能修改预算");
        var items = input.Items ?? [];
        if (items.Any(x => x.BudgetAmount < 0)) return (null, "预算金额不能为负数");
        var codes = items.Select(x => x.AccountCode.Trim()).ToList();
        if (codes.Any(string.IsNullOrWhiteSpace)) return (null, "预算科目编码不能为空");
        if (codes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != codes.Count) return (null, "预算科目不能重复");
        var accounts = await db.Accounts.Where(x => codes.Contains(x.AccountCode)).ToDictionaryAsync(x => x.AccountCode, ct);
        var missing = codes.FirstOrDefault(x => !accounts.ContainsKey(x));
        if (missing is not null) return (null, $"会计科目 {missing} 不存在");

        var old = await db.BudgetItems.Where(x => x.PeriodId == periodId).ToListAsync(ct);
        db.BudgetItems.RemoveRange(old);
        foreach (var item in items)
        {
            var acct = accounts[item.AccountCode];
            db.BudgetItems.Add(new FinBudgetItem
            {
                PeriodId = periodId, AccountId = acct.AccountId, AccountCode = acct.AccountCode,
                AccountName = acct.AccountName, BudgetAmount = item.BudgetAmount,
                UpdatedBy = userId, UpdatedAt = DateTime.UtcNow,
            });
        }
        await db.SaveChangesAsync(ct);
        return await GetAsync(periodId, ct);
    }
}
