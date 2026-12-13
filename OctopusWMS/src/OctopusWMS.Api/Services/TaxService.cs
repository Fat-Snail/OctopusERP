using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

/// <summary>
/// FIX-07 贸易术语规范化与校验。DDP = 卖方完税（关税 + VAT），DDU = 买方完税（仅关税）。
/// 空值统一按 DDP 处理，与历史单据既有口径保持一致。
/// </summary>
public static class Incoterms
{
    public const string Ddp = "DDP";
    public const string Ddu = "DDU";

    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase) { Ddp, Ddu };

    public static string Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Ddp : value.Trim().ToUpperInvariant();

    public static bool IsValid(string? value) => All.Contains(Normalize(value));
}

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
public class TaxService(WmsDbContext db, CurrencyService currency, OutboundCustomsInfoService customsInfo)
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
        var incoterm = Incoterms.Normalize(req.Incoterm);
        if (!Incoterms.IsValid(incoterm)) return (null, "贸易术语只能是 DDP / DDU");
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

    /// <summary>
    /// 按出库单明细逐行估算税费并写入快照。
    /// 每行按自身 HS Code 匹配税率、申报价值按「单件申报价 × 数量」计算，
    /// 汇总各行税费。修复原实现只用首个商品 HS 且漏乘数量的缺陷。
    /// </summary>
    public async Task<(TaxQuote? Quote, string? Error)> QuoteForOutboundAsync(long outboundId)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OutboundId == outboundId);
        if (order is null) return (null, "出库单不存在");

        // 阶段 2 收尾：目的国 / 币种 / 贸易术语统一走外挂服务读取（外挂优先、回退主表）
        var customs = await customsInfo.GetForOrderAsync(order);
        var country = (customs.DestinationCountry ?? "CN").Trim().ToUpperInvariant();
        var currencyCode = string.IsNullOrWhiteSpace(customs.CurrencyCode) ? "USD" : customs.CurrencyCode.Trim().ToUpperInvariant();
        // FIX-07：读取出库单落库的贸易术语；空值或历史脏数据兜底为 DDP，不改变既有口径，
        // 避免非法值走进 vat 分支被误判为 DDU。
        var incoterm = Incoterms.IsValid(customs.Incoterm) ? Incoterms.Normalize(customs.Incoterm) : Incoterms.Ddp;
        var date = DateTime.UtcNow.Date;

        // 逐行取跨境档案：单件申报价 × 本行数量 = 本行申报价值
        var lines = new List<(string HsCode, decimal Value, string ProductName)>();
        foreach (var item in order.Items)
        {
            if (!item.PlmProductId.HasValue) continue;
            var profile = await db.CustomsProducts.FirstOrDefaultAsync(x => x.PlmProductId == item.PlmProductId.Value);
            if (profile is null) continue;
            lines.Add((profile.HsCode, profile.DeclareValue * item.RequestedQty, item.ProductName));
        }
        if (lines.Count == 0) return (null, "出库商品均缺少跨境档案，无法估算税费");

        var allRates = await db.TaxRates.Where(x => x.CountryCode == country && x.EffectiveFrom <= date
                && (x.EffectiveTo == null || x.EffectiveTo >= date))
            .ToListAsync();

        decimal duty = 0, vat = 0;
        var hsCodes = new List<string>();
        var matchedLabels = new List<string>();
        foreach (var line in lines)
        {
            var matched = allRates.Where(x => x.HsCode == "*" || line.HsCode.StartsWith(x.HsCode)
                || x.HsCode.StartsWith(line.HsCode)).OrderByDescending(x => x.HsCode.Length).ToList();
            if (matched.Count == 0)
                return (null, $"缺少 {country} 在 {date:yyyy-MM-dd} 生效的税率（HS {line.HsCode} / {line.ProductName}）");

            if (!hsCodes.Contains(line.HsCode)) hsCodes.Add(line.HsCode);
            foreach (var label in matched.Select(x => $"{x.TaxType}:{x.Rate:P2}"))
                if (!matchedLabels.Contains(label)) matchedLabels.Add(label);

            var threshold = matched.Max(x => x.MinValue);
            if (line.Value < threshold) continue; // 本行低于起征点，不征税

            // 本行关税：仅 duty 税种；本行 VAT/销售税：DDP 下以「申报价 + 本行关税」为基数
            var lineDuty = matched.Where(x => x.TaxType == "duty").Sum(x => line.Value * x.Rate);
            duty += lineDuty;
            if (incoterm == "DDP")
                vat += matched.Where(x => x.TaxType != "duty").Sum(x => (line.Value + lineDuty) * x.Rate);
        }

        var total = duty + vat;
        decimal? baseTotal = null;
        string? baseCurrency = null;
        if (total > 0)
        {
            var (converted, _, error) = await currency.ConvertAsync(
                new ConvertRequest(total, currencyCode, "CNY", date));
            if (error is null) { baseTotal = converted; baseCurrency = "CNY"; }
        }

        var quote = new TaxQuote(
            country,
            string.Join(",", hsCodes),
            currencyCode,
            incoterm,
            lines.Sum(x => x.Value),
            duty, vat, total, baseTotal, baseCurrency,
            matchedLabels);

        order.EstimatedTaxAmount = quote.TotalTax;
        order.TaxQuoteJson = JsonSerializer.Serialize(quote);
        await db.SaveChangesAsync();
        return (quote, null);
    }
}
