using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

public record UpsertTaxRateRequest(
    string CountryCode, string HsCode, string TaxType, decimal Rate,
    decimal MinValue, string Currency, DateTime EffectiveFrom, DateTime? EffectiveTo, string? Remark);

public record TaxQuoteRequest(
    string DestinationCountry, string HsCode, decimal DeclareValue,
    string Currency, string Incoterm, DateTime? QuoteDate = null);

/// <summary>
/// CB-25 关税与增值税：HS 税率表按目的国/税则号/生效日命中；
/// DDP 含关税+增值税，DDU 只含关税；低于起征点免征。
/// </summary>
public class TaxService(WmsDbContext db, CurrencyService currency)
{
    public static readonly string[] TaxTypes = ["duty", "vat", "sales_tax", "ioss", "oss"];

    public async Task<object> GetRatesAsync()
    {
        var rows = await db.TaxRates.OrderByDescending(x => x.EffectiveFrom).ThenBy(x => x.CountryCode).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsTaxRate? Rate, string? Error)> UpsertAsync(UpsertTaxRateRequest req)
    {
        var country = (req.CountryCode ?? "").Trim().ToUpperInvariant();
        var type = (req.TaxType ?? "").Trim().ToLowerInvariant();
        if (country.Length != 2) return (null, "目的国必须是 ISO 两位码");
        if (!TaxTypes.Contains(type)) return (null, $"税种必须是 {string.Join("/", TaxTypes)}");
        if (req.Rate < 0) return (null, "税率不能为负数");
        var existing = await db.TaxRates.FirstOrDefaultAsync(x =>
            x.CountryCode == country && x.HsCode == req.HsCode && x.TaxType == type && x.EffectiveFrom == req.EffectiveFrom);
        if (existing is null)
        {
            existing = new WmsTaxRate
            {
                CountryCode = country, HsCode = req.HsCode, TaxType = type,
                EffectiveFrom = req.EffectiveFrom, CreatedAt = DateTime.UtcNow,
            };
            db.TaxRates.Add(existing);
        }
        existing.Rate = req.Rate;
        existing.MinValue = req.MinValue;
        existing.Currency = string.IsNullOrWhiteSpace(req.Currency) ? "USD" : req.Currency.Trim().ToUpperInvariant();
        existing.EffectiveTo = req.EffectiveTo;
        existing.Remark = req.Remark;
        await db.SaveChangesAsync();
        return (existing, null);
    }

    public async Task<(TaxQuote? Quote, string? Error)> QuoteAsync(TaxQuoteRequest req)
    {
        var country = (req.DestinationCountry ?? "").Trim().ToUpperInvariant();
        var incoterm = string.IsNullOrWhiteSpace(req.Incoterm) ? "DDP" : req.Incoterm.Trim().ToUpperInvariant();
        if (incoterm is not ("DDP" or "DDU")) return (null, "贸易术语只能是 DDP / DDU");
        if (req.DeclareValue < 0) return (null, "申报价值不能为负数");

        var date = (req.QuoteDate ?? DateTime.UtcNow).Date;
        var rates = await db.TaxRates.Where(x => x.CountryCode == country && x.EffectiveFrom <= date
                && (x.EffectiveTo == null || x.EffectiveTo >= date))
            .ToListAsync();
        var matched = rates.Where(x => x.HsCode == "*" || req.HsCode.StartsWith(x.HsCode)
            || x.HsCode.StartsWith(req.HsCode)).OrderByDescending(x => x.HsCode.Length).ToList();
        if (matched.Count == 0) return (null, $"缺少 {country} 在 {date:yyyy-MM-dd} 生效的税率");

        var threshold = matched.Max(x => x.MinValue);
        decimal duty = 0, vat = 0;
        if (req.DeclareValue >= threshold)
        {
            foreach (var r in matched)
            {
                if (r.TaxType == "duty") duty += req.DeclareValue * r.Rate;
                else if (incoterm == "DDP") vat += (req.DeclareValue + duty) * r.Rate;
            }
        }
        var total = duty + vat;
        decimal? baseTotal = null;
        string? baseCurrency = null;
        if (total > 0)
        {
            var (converted, _, error) = await currency.ConvertAsync(
                new ConvertRequest(total, string.IsNullOrWhiteSpace(req.Currency) ? "USD" : req.Currency, "CNY", date));
            if (error is null) { baseTotal = converted; baseCurrency = "CNY"; }
        }

        return (new TaxQuote(
            country, req.HsCode, req.Currency, incoterm, req.DeclareValue,
            duty, vat, total, baseTotal, baseCurrency,
            matched.Select(x => $"{x.TaxType}:{x.Rate:P2}").ToList()), null);
    }

    /// <summary>按出库单明细汇总申报价值并写入预估税费快照。</summary>
    public async Task<(TaxQuote? Quote, string? Error)> QuoteForOutboundAsync(long outboundId)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OutboundId == outboundId);
        if (order is null) return (null, "出库单不存在");
        var profiles = new List<WmsCustomsProduct>();
        foreach (var item in order.Items)
        {
            var profile = await db.CustomsProducts.FirstOrDefaultAsync(x => x.PlmProductId == item.PlmProductId);
            if (profile is not null) profiles.Add(profile);
        }
        if (profiles.Count == 0) return (null, "出库商品均缺少跨境档案，无法估算税费");
        var value = profiles.Sum(x => x.DeclareValue);
        var (quote, error) = await QuoteAsync(new TaxQuoteRequest(
            order.DestinationCountry ?? "CN", profiles[0].HsCode, value,
            order.CurrencyCode ?? "USD", "DDP"));
        if (error is not null) return (null, error);
        order.EstimatedTaxAmount = quote!.TotalTax;
        order.TaxQuoteJson = JsonSerializer.Serialize(quote);
        await db.SaveChangesAsync();
        return (quote, null);
    }
}
