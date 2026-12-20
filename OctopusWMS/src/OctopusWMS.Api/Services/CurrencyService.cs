using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>CB-04 汇率维护请求；Rate = 1 基准币兑换多少目标币。</summary>
public record UpsertRateRequest(string CurrencyCode, decimal Rate, DateTime RateDate, string? Source = null);
public record ConvertRequest(decimal Amount, string From, string To, DateTime? RateDate = null);
public record RecordAmountRequest(string RefType, string RefNo, string CurrencyCode, decimal Amount, DateTime? RateDate = null);

/// <summary>
/// CB-04 多币种与汇率：基准币默认 CNY，按日期就近取汇率（<= 指定日期的最新一条）；
/// 所有费用/成本落双金额台账，可过账到 FIN 凭证。
/// </summary>
public class CurrencyService(WmsDbContext db, WebhookSender webhook)
{
    public string BaseCurrency { get; } = "CNY";

    public async Task<object> GetRatesAsync()
    {
        var rows = await db.ExchangeRates.OrderByDescending(x => x.RateDate).ThenBy(x => x.CurrencyCode).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsExchangeRate? Rate, string? Error)> UpsertAsync(UpsertRateRequest req)
    {
        var code = req.CurrencyCode?.Trim().ToUpperInvariant() ?? "";
        if (code.Length != 3) return (null, "币种必须是三位 ISO 代码");
        if (req.Rate <= 0) return (null, "汇率必须大于 0");
        var date = req.RateDate.Date;
        var existing = await db.ExchangeRates.FirstOrDefaultAsync(
            x => x.BaseCurrency == BaseCurrency && x.CurrencyCode == code && x.RateDate == date);
        if (existing is null)
        {
            existing = new WmsExchangeRate
            {
                BaseCurrency = BaseCurrency, CurrencyCode = code, RateDate = date,
                CreatedAt = DateTime.UtcNow,
            };
            db.ExchangeRates.Add(existing);
        }
        existing.Rate = req.Rate;
        existing.Source = req.Source;
        existing.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (existing, null);
    }

    private async Task<decimal> RateToBaseAsync(string currency, DateTime date)
    {
        var code = (currency ?? "").Trim().ToUpperInvariant();
        if (code == BaseCurrency) return 1m;
        var rate = await db.ExchangeRates
            .Where(x => x.BaseCurrency == BaseCurrency && x.CurrencyCode == code && x.RateDate <= date)
            .OrderByDescending(x => x.RateDate).FirstOrDefaultAsync();
        return rate?.Rate ?? 0m;
    }

    public async Task<(decimal Amount, decimal Rate, string? Error)> ConvertAsync(ConvertRequest req)
    {
        var from = (req.From ?? "").Trim().ToUpperInvariant();
        var to = (req.To ?? "").Trim().ToUpperInvariant();
        if (from.Length != 3 || to.Length != 3) return (0, 0, "币种必须是三位 ISO 代码");
        var date = (req.RateDate ?? DateTime.UtcNow).Date;
        var fromRate = await RateToBaseAsync(from, date);
        if (fromRate <= 0) return (0, 0, $"缺少 {from} 在 {date:yyyy-MM-dd} 或之前的汇率");
        var toRate = await RateToBaseAsync(to, date);
        if (toRate <= 0) return (0, 0, $"缺少 {to} 在 {date:yyyy-MM-dd} 或之前的汇率");
        return (req.Amount / fromRate * toRate, toRate, null);
    }

    /// <summary>登记双金额（原币 + 本位币）；同一业务单据+币种幂等返回已有记录。</summary>
    public async Task<(WmsCurrencyAmount? Item, string? Error)> RecordAsync(RecordAmountRequest req)
    {
        var code = (req.CurrencyCode ?? "").Trim().ToUpperInvariant();
        if (code.Length != 3) return (null, "币种必须是三位 ISO 代码");
        var existing = await db.CurrencyAmounts.FirstOrDefaultAsync(
            x => x.RefType == req.RefType && x.RefNo == req.RefNo && x.CurrencyCode == code);
        if (existing != null) return (existing, null);

        var date = (req.RateDate ?? DateTime.UtcNow).Date;
        var rate = await RateToBaseAsync(code, date);
        if (rate <= 0) return (null, $"缺少 {code} 在 {date:yyyy-MM-dd} 或之前的汇率");
        var item = new WmsCurrencyAmount
        {
            RefType = req.RefType, RefNo = req.RefNo, CurrencyCode = code,
            OriginalAmount = req.Amount, BaseCurrency = BaseCurrency,
            BaseAmount = req.Amount / rate, Rate = rate, RateDate = date,
            Status = "draft", CreatedAt = DateTime.UtcNow,
        };
        db.CurrencyAmounts.Add(item);
        await db.SaveChangesAsync();
        return (item, null);
    }

    public async Task<object> GetAmountsAsync(string? refType, string? refNo)
    {
        var q = db.CurrencyAmounts.AsQueryable();
        if (!string.IsNullOrWhiteSpace(refType)) q = q.Where(x => x.RefType == refType);
        if (!string.IsNullOrWhiteSpace(refNo)) q = q.Where(x => x.RefNo == refNo);
        var rows = await q.OrderByDescending(x => x.AmountId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    /// <summary>过账到 FIN：必须先得到 FIN 对已过账凭证的确认，才把本地金额标成 posted。</summary>
    public async Task<(WmsCurrencyAmount? Item, string? Error)> PostToFinAsync(long amountId, string voucherNo)
    {
        var item = await db.CurrencyAmounts.FindAsync(amountId);
        if (item is null) return (null, "金额记录不存在");
        if (item.Status == "posted") return (null, "该金额已过账");
        if (string.IsNullOrWhiteSpace(voucherNo)) return (null, "FIN 凭证号不能为空");

        var confirmed = await webhook.PostToFinAsync("/api/internal/vouchers", new
        {
            voucherNo, refType = item.RefType, refNo = item.RefNo,
            currency = item.CurrencyCode, originalAmount = item.OriginalAmount,
            baseCurrency = item.BaseCurrency, baseAmount = item.BaseAmount,
        });
        if (!confirmed) return (null, "FIN 未确认该凭证（不存在、未过账、金额不一致或服务不可用）");

        item.Status = "posted";
        item.FinVoucherNo = voucherNo;
        await db.SaveChangesAsync();
        return (item, null);
    }
}
