using Microsoft.EntityFrameworkCore;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Services;

public record PriceQuoteLine(
    long ItemId, string ProductName, string? SkuCode, decimal Quantity,
    decimal ListPrice, decimal UnitPrice, decimal DiscountRate,
    decimal? CostPrice, decimal? MarginRate, string PriceSource, string? PriceListName);

public record PriceQuoteResult(
    IReadOnlyList<PriceQuoteLine> Lines,
    decimal SubtotalAmount, decimal TotalAmount, decimal DiscountAmount,
    decimal? TotalCost, decimal? MarginRate, string? PriceListName);

/// <summary>
/// 定价引擎：按客户维度匹配价目表（客户专属 > 类型+等级 > 类型 > 默认），
/// 取价后冻结价格快照，并计算折扣率与毛利。
/// </summary>
public class PricingService(CrmDbContext db, PlmProductService plm)
{
    public async Task<CrmPriceList?> ResolvePriceListAsync(long customerId, long? preferredId = null)
    {
        var now = DateTime.UtcNow;
        if (preferredId.HasValue)
        {
            var preferred = await db.PriceLists.FirstOrDefaultAsync(x =>
                x.PriceListId == preferredId && x.Status == "active"
                && (!x.EffectiveFrom.HasValue || x.EffectiveFrom.Value <= now)
                && (!x.EffectiveTo.HasValue || x.EffectiveTo.Value >= now));
            if (preferred != null) return preferred;
        }

        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.CustomerId == customerId);
        if (customer == null) return null;
        var candidates = await db.PriceLists.AsNoTracking()
            .Where(x => x.Status == "active"
                && (!x.EffectiveFrom.HasValue || x.EffectiveFrom.Value <= now)
                && (!x.EffectiveTo.HasValue || x.EffectiveTo.Value >= now))
            .OrderByDescending(x => x.Priority).ToListAsync();

        return candidates.FirstOrDefault(x => x.CustomerType == customer.CustomerType
                    && x.CustomerLevel == customer.Level && x.SourceChannel == customer.SourceChannel
                    && x.BusinessModel == customer.BusinessModel && x.CustomerType != null)
            ?? candidates.FirstOrDefault(x => x.CustomerType == customer.CustomerType
                    && x.CustomerLevel == customer.Level && x.CustomerType != null)
            ?? candidates.FirstOrDefault(x => x.CustomerType == customer.CustomerType && x.CustomerType != null)
            ?? candidates.FirstOrDefault(x => x.CustomerLevel == "A" && x.CustomerType == null && x.Priority > 0)
            ?? candidates.FirstOrDefault(x => x.CustomerType == null && x.CustomerLevel == null);
    }

    /// <summary>取价：只改内存中的明细，不落库；调用方决定是否保存。</summary>
    public async Task<PriceQuoteResult> PriceQuoteAsync(long quoteId)
    {
        var quote = await db.Quotes.Include(x => x.Items).FirstOrDefaultAsync(x => x.QuoteId == quoteId);
        if (quote == null) return new PriceQuoteResult([], 0, 0, 0, null, null, null);

        var priceList = await ResolvePriceListAsync(quote.CustomerId, quote.PriceListId);
        var priceItems = priceList == null ? [] : await db.PriceListItems.AsNoTracking()
            .Where(x => x.PriceListId == priceList.PriceListId).ToListAsync();
        var plmIds = quote.Items.Where(x => x.PlmProductId.HasValue)
            .Select(x => x.PlmProductId!.Value).Distinct().ToList();
        var plmProducts = await plm.GetBatchAsync(plmIds);

        var lines = new List<PriceQuoteLine>();
        foreach (var item in quote.Items.OrderBy(x => x.SortOrder))
        {
            decimal listPrice = item.ListPrice > 0 ? item.ListPrice : item.UnitPrice;
            var source = "manual";
            var plName = (string?)null;

            var plItem = priceItems.FirstOrDefault(x =>
                (!string.IsNullOrWhiteSpace(item.SkuCode) && x.SkuCode == item.SkuCode)
                || (item.PlmProductId.HasValue && x.PlmProductId == item.PlmProductId));
            if (plItem != null)
            {
                listPrice = plItem.UnitPrice;
                source = "price_list";
                plName = priceList!.Name;
            }
            else
            {
                var p = plmProducts.FirstOrDefault(x => x.ProductId == item.PlmProductId);
                var sku = string.IsNullOrWhiteSpace(item.SkuCode)
                    ? p?.Skus.FirstOrDefault() : p?.Skus.FirstOrDefault(x => x.SkuCode == item.SkuCode);
                if (sku != null && sku.Price > 0)
                {
                    listPrice = sku.Price;
                    source = "price_list";
                    plName = "PLM 标准价";
                }
            }

            // A 级客户价目表用系数体现折扣（无明细时按 95 折）
            if (priceList?.Code == "PL-LEVEL-A" && plItem == null && source == "price_list")
                listPrice = decimal.Round(listPrice * 0.95m, 2, MidpointRounding.AwayFromZero);

            var unitPrice = item.PriceSource == "manual" ? listPrice : item.UnitPrice;
            var discountRate = listPrice > 0 ? Math.Max(0m, 1m - unitPrice / listPrice) : 0m;
            var costPrice = item.CostPrice;
            if (!costPrice.HasValue)
            {
                var p = plmProducts.FirstOrDefault(x => x.ProductId == item.PlmProductId);
                var sku = string.IsNullOrWhiteSpace(item.SkuCode)
                    ? p?.Skus.FirstOrDefault() : p?.Skus.FirstOrDefault(x => x.SkuCode == item.SkuCode);
                costPrice = sku?.CostPrice;
            }
            var marginRate = costPrice.HasValue && unitPrice > 0
                ? (unitPrice - costPrice.Value) / unitPrice : (decimal?)null;

            lines.Add(new PriceQuoteLine(item.ItemId, item.ProductName, item.SkuCode, item.Quantity,
                listPrice, unitPrice, discountRate, costPrice, marginRate, source, plName));
        }

        var subtotal = lines.Sum(x => x.ListPrice * x.Quantity);
        var total = lines.Sum(x => x.UnitPrice * x.Quantity);
        var cost = lines.Any(x => x.CostPrice.HasValue)
            ? lines.Where(x => x.CostPrice.HasValue).Sum(x => x.CostPrice!.Value * x.Quantity)
            : (decimal?)null;
        decimal? margin = total > 0 && cost.HasValue && cost.Value > 0 ? (total - cost.Value) / total : (decimal?)null;
        return new PriceQuoteResult(lines, subtotal, total, subtotal - total, cost, margin,
            priceList?.Name ?? "PLM 标准价");
    }

    /// <summary>取价并落库：写入明细价格快照，重算总价与毛利。</summary>
    public async Task<PriceQuoteResult> ApplyPriceAsync(long quoteId, long? priceListId = null)
    {
        var quote = await db.Quotes.FindAsync(quoteId);
        if (quote == null) return new PriceQuoteResult([], 0, 0, 0, null, null, null);
        if (quote.Status != "draft") return new PriceQuoteResult([], 0, 0, 0, null, null, null);
        if (priceListId.HasValue) quote.PriceListId = priceListId;

        var result = await PriceQuoteAsync(quoteId);
        var items = await db.QuoteItems.Where(x => x.QuoteId == quoteId).ToListAsync();
        foreach (var item in items)
        {
            var line = result.Lines.FirstOrDefault(x => x.ItemId == item.ItemId);
            if (line == null) continue;
            item.ListPrice = line.ListPrice;
            item.UnitPrice = line.UnitPrice;
            item.DiscountRate = line.DiscountRate;
            item.CostPrice = line.CostPrice;
            item.MarginRate = line.MarginRate;
            item.PriceSource = line.PriceSource;
            item.Amount = line.UnitPrice * line.Quantity;
        }
        quote.PriceListId = (await ResolvePriceListAsync(quote.CustomerId, quote.PriceListId))?.PriceListId;
        quote.SubtotalAmount = result.SubtotalAmount;
        quote.TotalAmount = result.TotalAmount;
        quote.DiscountAmount = result.DiscountAmount;
        quote.TotalCost = result.TotalCost;
        quote.TotalMarginRate = result.MarginRate;
        quote.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return result;
    }

    public async Task<decimal?> GetLastSoldPriceAsync(long customerId, long? plmProductId)
    {
        if (!plmProductId.HasValue) return null;
        var codes = await db.Contracts.AsNoTracking()
            .Where(x => x.CustomerId == customerId && x.Status != "draft")
            .Select(x => x.ContractId).ToListAsync();
        if (codes.Count == 0) return null;
        return await db.ContractItems.AsNoTracking()
            .Where(x => codes.Contains(x.ContractId) && x.PlmProductId == plmProductId)
            .OrderByDescending(x => x.ItemId).Select(x => (decimal?)x.UnitPrice).FirstOrDefaultAsync();
    }
}
