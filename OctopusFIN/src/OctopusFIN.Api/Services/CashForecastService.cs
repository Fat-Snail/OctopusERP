using Microsoft.EntityFrameworkCore;
using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Services;

public sealed record CashForecastDay(
    DateTime Date, decimal OpeningCash, decimal ExpectedInflow, decimal ExpectedOutflow,
    decimal NetCashFlow, decimal ClosingCash);

public sealed record CashForecastResult(
    DateTime AsOf, int Days, decimal OpeningCash, decimal OverdueReceivable, decimal OverduePayable,
    decimal TotalInflow, decimal TotalOutflow, decimal EndingCash, decimal LowestCash, DateTime? LowestCashDate,
    IReadOnlyList<CashForecastDay> Daily);

/// <summary>以总账货币资金科目为起点，用未结应收/应付的到期日做滚动现金预测。</summary>
public class CashForecastService(FinDbContext db)
{
    public async Task<CashForecastResult> GetAsync(DateTime? asOf = null, int days = 30, CancellationToken ct = default)
    {
        days = Math.Clamp(days, 1, 365);
        var day0 = (asOf ?? DateTime.UtcNow).Date;
        var nextDay = day0.AddDays(1);
        var windowEnd = day0.AddDays(days);

        var opening = await (
            from e in db.VoucherEntries.AsNoTracking()
            join v in db.Vouchers.AsNoTracking() on e.VoucherId equals v.VoucherId
            where v.Status == "posted" && v.VoucherDate < nextDay
                  && (e.AccountCode == "1001" || e.AccountCode == "1002")
            select new { e.DebitAmount, e.CreditAmount }).ToListAsync(ct);
        var openingCash = opening.Sum(x => x.DebitAmount - x.CreditAmount);

        var ar = await db.ArInvoices.AsNoTracking()
            .Where(x => x.Status != "void" && x.InvoiceDate < nextDay && x.Amount > x.ReceivedAmount + x.CreditedAmount)
            .Select(x => new { x.DueDate, x.InvoiceDate, x.Amount, x.ReceivedAmount, x.CreditedAmount }).ToListAsync(ct);
        var ap = await db.ApInvoices.AsNoTracking()
            .Where(x => x.Status != "void" && x.InvoiceDate < nextDay && x.Amount > x.PaidAmount)
            .Select(x => new { x.DueDate, x.InvoiceDate, x.Amount, x.PaidAmount }).ToListAsync(ct);

        var receivable = ar.Select(x => new { Due = (x.DueDate ?? x.InvoiceDate).Date, Amount = x.Amount - x.ReceivedAmount - x.CreditedAmount }).ToList();
        var payable = ap.Select(x => new { Due = (x.DueDate ?? x.InvoiceDate).Date, Amount = x.Amount - x.PaidAmount }).ToList();
        var overdueIn = receivable.Where(x => x.Due < day0).Sum(x => x.Amount);
        var overdueOut = payable.Where(x => x.Due < day0).Sum(x => x.Amount);
        var inflowByDay = receivable.Where(x => x.Due >= day0 && x.Due < windowEnd)
            .GroupBy(x => x.Due).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
        var outflowByDay = payable.Where(x => x.Due >= day0 && x.Due < windowEnd)
            .GroupBy(x => x.Due).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var daily = new List<CashForecastDay>();
        var cash = openingCash;
        decimal lowest = cash;
        DateTime? lowestDate = null;
        for (var i = 0; i < days; i++)
        {
            var date = day0.AddDays(i);
            var openingDay = cash;
            var inflow = inflowByDay.GetValueOrDefault(date) + (i == 0 ? overdueIn : 0m);
            var outflow = outflowByDay.GetValueOrDefault(date) + (i == 0 ? overdueOut : 0m);
            cash = openingDay + inflow - outflow;
            if (cash < lowest) { lowest = cash; lowestDate = date; }
            daily.Add(new CashForecastDay(date, openingDay, inflow, outflow, inflow - outflow, cash));
        }
        return new CashForecastResult(day0, days, openingCash, overdueIn, overdueOut,
            daily.Sum(x => x.ExpectedInflow), daily.Sum(x => x.ExpectedOutflow), cash,
            lowest, lowestDate, daily);
    }
}
