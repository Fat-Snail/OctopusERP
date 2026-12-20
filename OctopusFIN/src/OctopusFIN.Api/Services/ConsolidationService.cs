using Microsoft.EntityFrameworkCore;
using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Services;

public sealed record ConsolidationEliminationInput(
    string DebitAccountCode, string CreditAccountCode, decimal Amount, string? Memo);
public sealed record ConsolidatedTrialBalanceRow(
    string AccountCode, string AccountName, string Direction,
    decimal LedgerDebit, decimal LedgerCredit, decimal EliminationDebit, decimal EliminationCredit,
    decimal DebitTotal, decimal CreditTotal, decimal Balance);
public sealed record ConsolidatedOrganizationRow(
    long? OrganizationId, string OrganizationName, int VoucherCount, decimal DebitTotal, decimal CreditTotal);
public sealed record ConsolidatedTrialBalanceResponse(
    long PeriodId, string PeriodCode, int OrganizationCount, int VoucherCount,
    decimal TotalDebit, decimal TotalCredit, bool IsBalanced, decimal EliminationAmount,
    IReadOnlyList<ConsolidatedTrialBalanceRow> Rows, IReadOnlyList<ConsolidatedOrganizationRow> Organizations,
    IReadOnlyList<FinConsolidationElimination> Eliminations);

/// <summary>集团合并试算层：汇总所有组织已过账凭证，再叠加独立的集团抵销分录。</summary>
public class ConsolidationService(FinDbContext db)
{
    public async Task<List<FinConsolidationElimination>> ListEliminationsAsync(long? periodId = null, CancellationToken ct = default)
    {
        var q = db.ConsolidationEliminations.AsNoTracking();
        if (periodId.HasValue) q = q.Where(x => x.PeriodId == periodId.Value);
        return await q.OrderBy(x => x.Id).ToListAsync(ct);
    }

    public async Task<(FinConsolidationElimination? Row, string? Error)> AddEliminationAsync(
        long periodId, ConsolidationEliminationInput input, long userId, CancellationToken ct = default)
    {
        if (!await db.Periods.AnyAsync(x => x.PeriodId == periodId, ct)) return (null, "期间不存在");
        if (input.Amount <= 0) return (null, "抵销金额必须大于 0");
        var debitCode = (input.DebitAccountCode ?? "").Trim();
        var creditCode = (input.CreditAccountCode ?? "").Trim();
        if (debitCode.Length == 0 || creditCode.Length == 0) return (null, "借方和贷方科目不能为空");
        if (debitCode == creditCode) return (null, "借方和贷方不能是同一科目");
        var accounts = await db.Accounts.Where(x => x.AccountCode == debitCode || x.AccountCode == creditCode)
            .ToListAsync(ct);
        var debit = accounts.FirstOrDefault(x => x.AccountCode == debitCode);
        var credit = accounts.FirstOrDefault(x => x.AccountCode == creditCode);
        if (debit is null) return (null, $"借方科目 {debitCode} 不存在");
        if (credit is null) return (null, $"贷方科目 {creditCode} 不存在");
        var row = new FinConsolidationElimination
        {
            PeriodId = periodId, DebitAccountId = debit.AccountId, CreditAccountId = credit.AccountId,
            DebitAccountCode = debitCode, DebitAccountName = debit.AccountName,
            CreditAccountCode = creditCode, CreditAccountName = credit.AccountName,
            Amount = input.Amount, Memo = string.IsNullOrWhiteSpace(input.Memo) ? "集团内部交易抵销" : input.Memo.Trim(),
            CreatedBy = userId, CreatedAt = DateTime.UtcNow,
        };
        db.ConsolidationEliminations.Add(row);
        await db.SaveChangesAsync(ct);
        return (row, null);
    }

    public async Task<string?> DeleteEliminationAsync(long id, CancellationToken ct = default)
    {
        var row = await db.ConsolidationEliminations.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row is null) return "抵销分录不存在";
        db.ConsolidationEliminations.Remove(row);
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<(ConsolidatedTrialBalanceResponse? Result, string? Error)> GetTrialBalanceAsync(
        long periodId, CancellationToken ct = default)
    {
        var period = await db.Periods.AsNoTracking().FirstOrDefaultAsync(x => x.PeriodId == periodId, ct);
        if (period is null) return (null, "期间不存在");
        var entries = await (
            from e in db.VoucherEntries.AsNoTracking()
            join v in db.Vouchers.AsNoTracking() on e.VoucherId equals v.VoucherId
            where v.PeriodId == periodId && v.Status == "posted"
            select new { e.AccountId, e.AccountCode, e.AccountName, e.DebitAmount, e.CreditAmount, v.VoucherId, v.OrganizationId }
        ).ToListAsync(ct);
        var eliminations = await db.ConsolidationEliminations.AsNoTracking().Where(x => x.PeriodId == periodId)
            .OrderBy(x => x.Id).ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(x => x.AccountId, ct);

        var ledgerByAccount = entries.GroupBy(x => x.AccountId).ToDictionary(g => g.Key,
            g => (Debit: g.Sum(x => x.DebitAmount), Credit: g.Sum(x => x.CreditAmount)));
        var eliminationByAccount = eliminations.SelectMany(x => new[]
        {
            (AccountId: x.DebitAccountId, Debit: x.Amount, Credit: 0m),
            (AccountId: x.CreditAccountId, Debit: 0m, Credit: x.Amount),
        }).GroupBy(x => x.AccountId).ToDictionary(g => g.Key,
            g => (Debit: g.Sum(x => x.Debit), Credit: g.Sum(x => x.Credit)));
        var rows = accounts.Values.Where(a => ledgerByAccount.ContainsKey(a.AccountId) || eliminationByAccount.ContainsKey(a.AccountId))
            .Select(a =>
            {
                var ledger = ledgerByAccount.GetValueOrDefault(a.AccountId);
                var elimination = eliminationByAccount.GetValueOrDefault(a.AccountId);
                var debit = ledger.Debit + elimination.Debit;
                var credit = ledger.Credit + elimination.Credit;
                return new ConsolidatedTrialBalanceRow(a.AccountCode, a.AccountName, a.Direction,
                    ledger.Debit, ledger.Credit, elimination.Debit, elimination.Credit, debit, credit,
                    a.Direction == "debit" ? debit - credit : credit - debit);
            }).OrderBy(x => x.AccountCode).ToList();

        var organizationNames = await db.Organizations.AsNoTracking().ToDictionaryAsync(x => x.OrganizationId, x => x.OrgName, ct);
        var orgRows = entries.GroupBy(x => x.OrganizationId).Select(g => new ConsolidatedOrganizationRow(
            g.Key, g.Key.HasValue ? organizationNames.GetValueOrDefault(g.Key.Value) ?? $"组织 {g.Key}" : "未归属组织",
            g.Select(x => x.VoucherId).Distinct().Count(), g.Sum(x => x.DebitAmount),
            g.Sum(x => x.CreditAmount))).OrderBy(x => x.OrganizationId).ToList();
        var totalDebit = rows.Sum(x => x.DebitTotal);
        var totalCredit = rows.Sum(x => x.CreditTotal);
        return (new ConsolidatedTrialBalanceResponse(period.PeriodId, period.PeriodCode,
            orgRows.Count(x => x.OrganizationId.HasValue), entries.Select(x => x.VoucherId).Distinct().Count(),
            totalDebit, totalCredit, totalDebit == totalCredit, eliminations.Sum(x => x.Amount),
            rows, orgRows, eliminations), null);
    }
}
