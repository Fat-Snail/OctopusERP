using Microsoft.EntityFrameworkCore;
using OctopusCommon.Services;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Services;

// ── YE-34：RFQ 询价 / 分项报价 / 阶梯价 / 比价 / 定标转采购单 ────────────────

public sealed record RfqItemInput(
    string MaterialCode, string MaterialName, string? Unit, decimal Quantity,
    string? SpecJson = null, DateTime? RequiredDate = null, string? Remark = null);

public sealed record RfqCreateInput(
    string Title, long? SourceRequisitionId, DateTime? RequiredDate,
    decimal EstFirstBatchQty, decimal EstAnnualQty, string? Remark,
    IReadOnlyList<RfqItemInput>? Items);

public sealed record RfqUpdateInput(
    string? Title, DateTime? RequiredDate, decimal EstFirstBatchQty, decimal EstAnnualQty,
    string? Remark, IReadOnlyList<RfqItemInput>? Items);

public sealed record RfqSendInput(IReadOnlyList<long> SupplierIds);

public sealed record RfqQuoteTierInput(decimal MinQty, decimal? MaxQty, decimal UnitPrice);

public sealed record RfqQuoteLineInput(
    long RfqItemId, string CostType, string ItemName, string? SpecText,
    decimal UnitPrice, decimal Quantity, string? Unit,
    bool? TaxIncluded, bool? FreightIncluded, string? Note,
    IReadOnlyList<RfqQuoteTierInput>? Tiers);

public sealed record RfqQuoteInput(
    long SupplierId, bool? TaxIncluded, bool? FreightIncluded, string? QuoteRemark,
    int? DeliveryDays, DateTime? ValidUntil, IReadOnlyList<RfqQuoteLineInput> Lines);

public sealed record RfqListRow(
    long RfqId, string RfqCode, string Title, string Status, long BuyerId, string? BuyerName,
    decimal EstFirstBatchQty, decimal EstAnnualQty, DateTime? RequiredDate,
    int ItemCount, int QuoteCount, int SubmittedQuoteCount,
    long? AwardSupplierId, string? AwardSupplierName,
    long? ConvertedPurchaseOrderId, DateTime CreatedAt, DateTime UpdatedAt);

public sealed record RfqTierDto(long TierId, decimal MinQty, decimal? MaxQty, decimal UnitPrice);

public sealed record RfqQuoteLineDto(
    long QuoteLineId, long RfqItemId, string CostType, string ItemName, string? SpecText,
    decimal UnitPrice, decimal Quantity, string? Unit,
    bool TaxIncluded, bool FreightIncluded, string? Note,
    IReadOnlyList<RfqTierDto> Tiers);

public sealed record RfqQuoteDto(
    long QuoteId, long RfqId, long SupplierId, string SupplierName, string Status,
    bool TaxIncluded, bool FreightIncluded, string? QuoteRemark,
    DateTime? InvitedAt, DateTime? QuotedAt, DateTime? ValidUntil, int? DeliveryDays,
    decimal TotalAmount, IReadOnlyList<RfqQuoteLineDto> Lines);

public sealed record RfqItemDto(
    long RfqItemId, int LineNo, string MaterialCode, string MaterialName, string? Unit,
    decimal Quantity, string SpecJson, DateTime? RequiredDate, string? Remark);

public sealed record RfqDetailDto(
    long RfqId, string RfqCode, string Title, string Status, long BuyerId, string? BuyerName,
    long? SourceRequisitionId, DateTime? RequiredDate, decimal EstFirstBatchQty, decimal EstAnnualQty,
    string? Remark, long? AwardQuoteId, long? AwardSupplierId, string? AwardSupplierName,
    long? ConvertedPurchaseOrderId, DateTime CreatedAt, DateTime UpdatedAt,
    IReadOnlyList<RfqItemDto> Items, IReadOnlyList<RfqQuoteDto> Quotes);

public sealed record RfqCompareCell(long QuoteId, decimal UnitPrice, decimal PerSetAmount);

public sealed record RfqCompareRow(
    long RfqItemId, string MaterialCode, string MaterialName, string CostType, string ItemName,
    IReadOnlyList<RfqCompareCell> Cells);

public sealed record RfqCompareSupplier(
    long QuoteId, long SupplierId, string SupplierName, string Status,
    bool TaxIncluded, bool FreightIncluded, int? DeliveryDays, DateTime? ValidUntil,
    decimal PerSetPrice, decimal FirstBatchTotal, decimal AnnualPerSetPrice, decimal AnnualTotal,
    bool IsLowest, bool IsAwarded);

public sealed record RfqCompareResult(
    long RfqId, string RfqCode, string Title, decimal FirstBatchQty, decimal AnnualQty,
    IReadOnlyList<RfqCompareSupplier> Suppliers, IReadOnlyList<RfqCompareRow> Rows);

/// <summary>
/// RFQ 询价服务：把采购需求拆成供应商可报价的颗粒度，收多家分项报价（含阶梯价），
/// 横向比价后定标并转采购单。金额口径：分项行按「首单量」取阶梯单价，<c>Quantity</c> 为单套用量。
/// </summary>
public class RfqService(MesDbContext db, PurchaseOrderService purchaseOrders, UmcUserService umc)
{
    public static readonly string[] RfqStatuses = ["draft", "sent", "quoted", "awarded", "converted", "cancelled"];
    public static readonly string[] CostTypes = ["material", "process", "tooling", "packaging", "other"];
    public static readonly string[] QuoteStatuses = ["invited", "submitted", "selected", "rejected"];

    // ── 阶梯取价（纯函数，测试可直接调）────────────────────────────────
    public static decimal ResolveUnitPrice(IEnumerable<MesRfqQuoteTier> tiers, decimal fallback, decimal qty)
    {
        var tier = tiers
            .Where(t => t.MinQty <= qty && (t.MaxQty == null || qty <= t.MaxQty))
            .OrderByDescending(t => t.MinQty)
            .FirstOrDefault();
        return tier?.UnitPrice ?? fallback;
    }

    /// <summary>单套价 = Σ(该套分项行取档单价 × 单套用量)。</summary>
    public static decimal PerSetPrice(MesRfqQuote quote, decimal qty) =>
        quote.Lines.Sum(l => ResolveUnitPrice(l.Tiers, l.UnitPrice, qty) * Math.Max(0.0001m, l.Quantity));

    // ── 查询 ──────────────────────────────────────────────────────────
    public async Task<List<RfqListRow>> ListAsync(string? keyword, string? status, CancellationToken ct = default)
    {
        var q = db.Rfqs.AsNoTracking().Include(x => x.Items).Include(x => x.Quotes).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            q = q.Where(x => x.RfqCode.Contains(kw) || x.Title.Contains(kw));
        }
        var list = await q.OrderByDescending(x => x.RfqId).Take(200).ToListAsync(ct);

        var supplierIds = list.Where(x => x.AwardSupplierId.HasValue).Select(x => x.AwardSupplierId!.Value).Distinct().ToList();
        var suppliers = supplierIds.Count == 0
            ? new Dictionary<long, string>()
            : await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.SupplierId))
                .ToDictionaryAsync(s => s.SupplierId, s => s.SupplierName, ct);
        var buyerNames = await LoadUserNamesAsync(list.Select(x => x.BuyerId), ct);

        return list.Select(x => new RfqListRow(
            x.RfqId, x.RfqCode, x.Title, x.Status, x.BuyerId, buyerNames.GetValueOrDefault(x.BuyerId),
            x.EstFirstBatchQty, x.EstAnnualQty, x.RequiredDate,
            x.Items.Count, x.Quotes.Count, x.Quotes.Count(qt => qt.Status != "invited"),
            x.AwardSupplierId, x.AwardSupplierId.HasValue ? suppliers.GetValueOrDefault(x.AwardSupplierId.Value) : null,
            x.ConvertedPurchaseOrderId, x.CreatedAt, x.UpdatedAt)).ToList();
    }

    public async Task<RfqDetailDto?> GetAsync(long id, CancellationToken ct = default)
    {
        var rfq = await db.Rfqs.AsNoTracking()
            .Include(x => x.Items)
            .Include(x => x.Quotes).ThenInclude(x => x.Lines).ThenInclude(x => x.Tiers)
            .FirstOrDefaultAsync(x => x.RfqId == id, ct);
        if (rfq is null) return null;

        var supplierIds = rfq.Quotes.Select(x => x.SupplierId).Append(rfq.AwardSupplierId ?? 0).Where(x => x > 0).Distinct().ToList();
        var suppliers = supplierIds.Count == 0
            ? new Dictionary<long, string>()
            : await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.SupplierId))
                .ToDictionaryAsync(s => s.SupplierId, s => s.SupplierName, ct);
        var buyerNames = await LoadUserNamesAsync([rfq.BuyerId], ct);

        return new RfqDetailDto(
            rfq.RfqId, rfq.RfqCode, rfq.Title, rfq.Status, rfq.BuyerId, buyerNames.GetValueOrDefault(rfq.BuyerId),
            rfq.SourceRequisitionId, rfq.RequiredDate, rfq.EstFirstBatchQty, rfq.EstAnnualQty,
            rfq.Remark, rfq.AwardQuoteId, rfq.AwardSupplierId,
            rfq.AwardSupplierId.HasValue ? suppliers.GetValueOrDefault(rfq.AwardSupplierId.Value) : null,
            rfq.ConvertedPurchaseOrderId, rfq.CreatedAt, rfq.UpdatedAt,
            rfq.Items.OrderBy(x => x.LineNo).Select(i => new RfqItemDto(
                i.RfqItemId, i.LineNo, i.MaterialCode, i.MaterialName, i.Unit, i.Quantity,
                i.SpecJson, i.RequiredDate, i.Remark)).ToList(),
            rfq.Quotes.OrderBy(x => x.QuoteId).Select(qt => new RfqQuoteDto(
                qt.QuoteId, qt.RfqId, qt.SupplierId, suppliers.GetValueOrDefault(qt.SupplierId) ?? $"供应商#{qt.SupplierId}",
                qt.Status, qt.TaxIncluded, qt.FreightIncluded, qt.QuoteRemark,
                qt.InvitedAt, qt.QuotedAt, qt.ValidUntil, qt.DeliveryDays, qt.TotalAmount,
                qt.Lines.OrderBy(l => l.QuoteLineId).Select(l => new RfqQuoteLineDto(
                    l.QuoteLineId, l.RfqItemId, l.CostType, l.ItemName, l.SpecText,
                    l.UnitPrice, l.Quantity, l.Unit, l.TaxIncluded, l.FreightIncluded, l.Note,
                    l.Tiers.OrderBy(t => t.MinQty).Select(t => new RfqTierDto(t.TierId, t.MinQty, t.MaxQty, t.UnitPrice)).ToList()
                )).ToList()
            )).ToList());
    }

    // ── 创建 / 修改 / 发送 ─────────────────────────────────────────────
    public async Task<(RfqDetailDto? Rfq, string? Error)> CreateAsync(RfqCreateInput input, long userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Title)) return (null, "询价标题不能为空");
        if (input.EstFirstBatchQty <= 0) return (null, "首单预估量必须大于 0");

        var items = input.Items?.ToList() ?? [];
        if (items.Count == 0 && input.SourceRequisitionId.HasValue)
        {
            var pr = await db.PurchaseRequisitions.AsNoTracking().Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.RequisitionId == input.SourceRequisitionId.Value, ct);
            if (pr is not null)
            {
                items = pr.Items.Select(i => new RfqItemInput(
                    i.MaterialCode, i.MaterialName, i.Unit, i.Quantity, null, i.RequiredDate, i.Remark)).ToList();
            }
        }
        if (items.Count == 0) return (null, "询价行不能为空：请至少拆出一项可报价物料");

        var rfq = new MesRfq
        {
            RfqCode = await NextRfqCodeAsync(ct),
            Title = input.Title.Trim(),
            SourceRequisitionId = input.SourceRequisitionId,
            BuyerId = userId,
            RequiredDate = input.RequiredDate?.ToUniversalTime(),
            EstFirstBatchQty = input.EstFirstBatchQty,
            EstAnnualQty = input.EstAnnualQty > 0 ? input.EstAnnualQty : input.EstFirstBatchQty,
            Status = "draft",
            Remark = input.Remark,
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            Items = items.Select((it, idx) => new MesRfqItem
            {
                LineNo = idx + 1,
                MaterialCode = it.MaterialCode ?? string.Empty,
                MaterialName = it.MaterialName ?? string.Empty,
                Unit = it.Unit,
                Quantity = it.Quantity > 0 ? it.Quantity : 1m,
                SpecJson = string.IsNullOrWhiteSpace(it.SpecJson) ? "{}" : it.SpecJson!,
                RequiredDate = it.RequiredDate?.ToUniversalTime(),
                Remark = it.Remark,
            }).ToList(),
        };
        db.Rfqs.Add(rfq);
        await db.SaveChangesAsync(ct);
        return (await GetAsync(rfq.RfqId, ct), null);
    }

    public async Task<(RfqDetailDto? Rfq, string? Error)> UpdateAsync(long id, RfqUpdateInput input, CancellationToken ct = default)
    {
        var rfq = await db.Rfqs.Include(x => x.Items).FirstOrDefaultAsync(x => x.RfqId == id, ct);
        if (rfq is null) return (null, "询价单不存在");
        if (rfq.Status != "draft") return (null, $"状态 {rfq.Status} 的询价单不可修改（仅草稿可改）");

        if (!string.IsNullOrWhiteSpace(input.Title)) rfq.Title = input.Title.Trim();
        rfq.RequiredDate = input.RequiredDate?.ToUniversalTime();
        rfq.EstFirstBatchQty = input.EstFirstBatchQty;
        rfq.EstAnnualQty = input.EstAnnualQty;
        rfq.Remark = input.Remark;
        rfq.UpdatedAt = DateTime.UtcNow;
        if (input.Items is { Count: > 0 })
        {
            db.RfqItems.RemoveRange(rfq.Items);
            rfq.Items = input.Items.Select((it, idx) => new MesRfqItem
            {
                RfqId = rfq.RfqId,
                LineNo = idx + 1,
                MaterialCode = it.MaterialCode,
                MaterialName = it.MaterialName,
                Unit = it.Unit,
                Quantity = it.Quantity > 0 ? it.Quantity : 1m,
                SpecJson = string.IsNullOrWhiteSpace(it.SpecJson) ? "{}" : it.SpecJson!,
                RequiredDate = it.RequiredDate?.ToUniversalTime(),
                Remark = it.Remark,
            }).ToList();
        }
        await db.SaveChangesAsync(ct);
        return (await GetAsync(id, ct), null);
    }

    public async Task<(RfqDetailDto? Rfq, string? Error)> SendAsync(long id, RfqSendInput input, CancellationToken ct = default)
    {
        var rfq = await db.Rfqs.Include(x => x.Quotes).FirstOrDefaultAsync(x => x.RfqId == id, ct);
        if (rfq is null) return (null, "询价单不存在");
        if (rfq.Status != "draft") return (null, $"状态 {rfq.Status} 的询价单不可重复发送");
        var supplierIds = (input.SupplierIds ?? []).Where(x => x > 0).Distinct().ToList();
        if (supplierIds.Count == 0) return (null, "至少选择一家供应商发价");

        var exists = await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.SupplierId))
            .Select(s => s.SupplierId).ToListAsync(ct);
        var missing = supplierIds.Where(x => !exists.Contains(x)).ToList();
        if (missing.Count > 0) return (null, $"供应商不存在：{string.Join(",", missing)}");

        var now = DateTime.UtcNow;
        foreach (var sid in supplierIds.Where(sid => rfq.Quotes.All(q => q.SupplierId != sid)))
        {
            db.RfqQuotes.Add(new MesRfqQuote
            {
                RfqId = rfq.RfqId, SupplierId = sid, Status = "invited", InvitedAt = now,
                TaxIncluded = true, FreightIncluded = true,
            });
        }
        rfq.Status = "sent";
        rfq.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return (await GetAsync(id, ct), null);
    }

    // ── 供应商报价（分项 + 阶梯）────────────────────────────────────────
    public async Task<(RfqDetailDto? Rfq, string? Error)> SubmitQuoteAsync(
        long rfqId, RfqQuoteInput input, CancellationToken ct = default)
    {
        var rfq = await db.Rfqs.Include(x => x.Items).Include(x => x.Quotes).ThenInclude(x => x.Lines).ThenInclude(x => x.Tiers)
            .FirstOrDefaultAsync(x => x.RfqId == rfqId, ct);
        if (rfq is null) return (null, "询价单不存在");
        if (rfq.Status is "draft" or "cancelled") return (null, $"状态 {rfq.Status} 的询价单不可录入报价");
        if (rfq.Status is "converted") return (null, "已转采购单的询价不可再录入报价");
        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.SupplierId == input.SupplierId, ct);
        if (supplier is null) return (null, "供应商不存在");

        var lines = input.Lines ?? [];
        if (lines.Count == 0) return (null, "报价行不能为空（素体/喷漆/模具/包装至少填一行）");
        var itemIds = rfq.Items.Select(x => x.RfqItemId).ToHashSet();
        foreach (var line in lines)
        {
            if (!itemIds.Contains(line.RfqItemId)) return (null, $"报价行引用的询价行 {line.RfqItemId} 不属于本询价单");
            var ct0 = (line.CostType ?? "other").Trim().ToLowerInvariant();
            if (!CostTypes.Contains(ct0)) return (null, $"未知成本类型：{line.CostType}");
            if (line.UnitPrice < 0) return (null, "单价不能为负");
            if (line.Tiers is { Count: > 0 })
            {
                foreach (var t in line.Tiers)
                {
                    if (t.MinQty < 0) return (null, "阶梯起量不能为负");
                    if (t.MaxQty.HasValue && t.MaxQty < t.MinQty) return (null, "阶梯止量不能小于起量");
                    if (t.UnitPrice < 0) return (null, "阶梯单价不能为负");
                }
            }
        }

        var quote = rfq.Quotes.FirstOrDefault(q => q.SupplierId == input.SupplierId);
        if (quote is null)
        {
            quote = new MesRfqQuote
            {
                RfqId = rfq.RfqId, SupplierId = input.SupplierId, InvitedAt = DateTime.UtcNow,
            };
            db.RfqQuotes.Add(quote);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            db.RfqQuoteTiers.RemoveRange(quote.Lines.SelectMany(l => l.Tiers));
            db.RfqQuoteLines.RemoveRange(quote.Lines);
            quote.Lines.Clear();
            await db.SaveChangesAsync(ct);
        }

        var now = DateTime.UtcNow;
        quote.TaxIncluded = input.TaxIncluded ?? true;
        quote.FreightIncluded = input.FreightIncluded ?? true;
        quote.QuoteRemark = input.QuoteRemark;
        quote.DeliveryDays = input.DeliveryDays;
        quote.ValidUntil = input.ValidUntil?.ToUniversalTime();
        quote.QuotedAt = now;
        quote.Status = "submitted";

        foreach (var line in lines)
        {
            var ct0 = (line.CostType ?? "other").Trim().ToLowerInvariant();
            var lineQty = line.Quantity > 0 ? line.Quantity : 1m;
            var entity = new MesRfqQuoteLine
            {
                QuoteId = quote.QuoteId,
                RfqItemId = line.RfqItemId,
                CostType = ct0,
                ItemName = string.IsNullOrWhiteSpace(line.ItemName) ? ct0 : line.ItemName.Trim(),
                SpecText = line.SpecText,
                UnitPrice = line.UnitPrice,
                Quantity = lineQty,
                Unit = line.Unit,
                TaxIncluded = line.TaxIncluded ?? quote.TaxIncluded,
                FreightIncluded = line.FreightIncluded ?? quote.FreightIncluded,
                Note = line.Note,
                Amount = Math.Round(line.UnitPrice * lineQty, 4, MidpointRounding.AwayFromZero),
                Tiers = (line.Tiers ?? []).Select(t => new MesRfqQuoteTier
                {
                    MinQty = t.MinQty, MaxQty = t.MaxQty, UnitPrice = t.UnitPrice,
                }).ToList(),
            };
            quote.Lines.Add(entity);
        }

        quote.TotalAmount = Math.Round(PerSetPrice(quote, rfq.EstFirstBatchQty) * rfq.EstFirstBatchQty, 4,
            MidpointRounding.AwayFromZero);

        // 只要有一家已报，询价状态从 sent 推进到 quoted；已定标的不回退
        if (rfq.Status == "sent") rfq.Status = "quoted";
        rfq.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return (await GetAsync(rfqId, ct), null);
    }

    // ── 比价看板 ───────────────────────────────────────────────────────
    public async Task<(RfqCompareResult? Compare, string? Error)> CompareAsync(long rfqId, CancellationToken ct = default)
    {
        var rfq = await db.Rfqs.AsNoTracking()
            .Include(x => x.Items)
            .Include(x => x.Quotes).ThenInclude(x => x.Lines).ThenInclude(x => x.Tiers)
            .FirstOrDefaultAsync(x => x.RfqId == rfqId, ct);
        if (rfq is null) return (null, "询价单不存在");

        var supplierIds = rfq.Quotes.Select(q => q.SupplierId).Distinct().ToList();
        var suppliers = supplierIds.Count == 0
            ? new Dictionary<long, string>()
            : await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.SupplierId))
                .ToDictionaryAsync(s => s.SupplierId, s => s.SupplierName, ct);

        var quotes = rfq.Quotes.Where(q => q.Status != "invited" || q.Lines.Count > 0).OrderBy(q => q.QuoteId).ToList();
        var first = rfq.EstFirstBatchQty > 0 ? rfq.EstFirstBatchQty : 1m;
        var annual = rfq.EstAnnualQty > 0 ? rfq.EstAnnualQty : first;

        var compareSuppliers = quotes.Select(q =>
        {
            var perSet = Math.Round(PerSetPrice(q, first), 4, MidpointRounding.AwayFromZero);
            var annualPerSet = Math.Round(PerSetPrice(q, annual), 4, MidpointRounding.AwayFromZero);
            return new RfqCompareSupplier(
                q.QuoteId, q.SupplierId, suppliers.GetValueOrDefault(q.SupplierId) ?? $"供应商#{q.SupplierId}",
                q.Status, q.TaxIncluded, q.FreightIncluded, q.DeliveryDays, q.ValidUntil,
                perSet, Math.Round(perSet * first, 2, MidpointRounding.AwayFromZero),
                annualPerSet, Math.Round(annualPerSet * annual, 2, MidpointRounding.AwayFromZero),
                false, rfq.AwardQuoteId == q.QuoteId);
        }).ToList();

        if (compareSuppliers.Count > 0)
        {
            var min = compareSuppliers.Min(x => x.PerSetPrice);
            compareSuppliers = compareSuppliers.Select(x => x with { IsLowest = x.PerSetPrice == min && min > 0 }).ToList();
        }

        // 行：按（询价行 × 成本类型）展开，每个单元格对应一家供应商该行的取档单价与单套贡献
        var rows = new List<RfqCompareRow>();
        foreach (var item in rfq.Items.OrderBy(x => x.LineNo))
        {
            var lineGroups = quotes
                .SelectMany(q => q.Lines.Where(l => l.RfqItemId == item.RfqItemId).Select(l => (q.QuoteId, Line: l)))
                .GroupBy(x => x.Line.CostType)
                .ToList();
            foreach (var grp in lineGroups.OrderBy(g => Array.IndexOf(CostTypes, g.Key)))
            {
                var firstLine = grp.First().Line;
                var cells = quotes.Select(q =>
                {
                    var line = q.Lines.FirstOrDefault(l => l.RfqItemId == item.RfqItemId && l.CostType == grp.Key);
                    if (line is null) return new RfqCompareCell(q.QuoteId, 0m, 0m);
                    var unit = ResolveUnitPrice(line.Tiers, line.UnitPrice, first);
                    return new RfqCompareCell(q.QuoteId, unit,
                        Math.Round(unit * Math.Max(0.0001m, line.Quantity), 4, MidpointRounding.AwayFromZero));
                }).ToList();
                rows.Add(new RfqCompareRow(item.RfqItemId, item.MaterialCode, item.MaterialName,
                    grp.Key, firstLine.ItemName, cells));
            }
        }

        return (new RfqCompareResult(rfq.RfqId, rfq.RfqCode, rfq.Title, first, annual, compareSuppliers, rows), null);
    }

    // ── 定标 / 转采购单 / 取消 ─────────────────────────────────────────
    public async Task<(RfqDetailDto? Rfq, string? Error)> AwardAsync(long rfqId, long quoteId, CancellationToken ct = default)
    {
        var rfq = await db.Rfqs.Include(x => x.Quotes).ThenInclude(x => x.Lines).ThenInclude(x => x.Tiers)
            .FirstOrDefaultAsync(x => x.RfqId == rfqId, ct);
        if (rfq is null) return (null, "询价单不存在");
        if (rfq.Status is "converted" or "cancelled") return (null, $"状态 {rfq.Status} 的询价单不可定标");
        var quote = rfq.Quotes.FirstOrDefault(q => q.QuoteId == quoteId);
        if (quote is null) return (null, "报价不存在或不属于本询价单");
        if (quote.Lines.Count == 0) return (null, "该供应商尚未录入报价，无法定标");

        var now = DateTime.UtcNow;
        foreach (var q in rfq.Quotes)
            q.Status = q.QuoteId == quoteId ? "selected" : (q.Lines.Count > 0 ? "rejected" : "invited");
        rfq.AwardQuoteId = quote.QuoteId;
        rfq.AwardSupplierId = quote.SupplierId;
        rfq.AwardedAt = now;
        rfq.Status = "awarded";
        rfq.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return (await GetAsync(rfqId, ct), null);
    }

    public async Task<(MesPurchaseOrder? Order, string? Error)> ConvertToPurchaseOrderAsync(
        long rfqId, long userId, CancellationToken ct = default)
    {
        var rfq = await db.Rfqs.Include(x => x.Items)
            .Include(x => x.Quotes).ThenInclude(x => x.Lines).ThenInclude(x => x.Tiers)
            .FirstOrDefaultAsync(x => x.RfqId == rfqId, ct);
        if (rfq is null) return (null, "询价单不存在");

        if (rfq.Status == "converted" && rfq.ConvertedPurchaseOrderId.HasValue)
        {
            var existing = await db.PurchaseOrders.Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.PurchaseId == rfq.ConvertedPurchaseOrderId.Value, ct);
            return existing is null ? (null, "询价单已转采购单但关联单据不存在") : (existing, null);
        }
        if (rfq.Status != "awarded" || !rfq.AwardQuoteId.HasValue || !rfq.AwardSupplierId.HasValue)
            return (null, "仅已定标的询价单可转采购单");

        var quote = rfq.Quotes.FirstOrDefault(q => q.QuoteId == rfq.AwardQuoteId.Value);
        if (quote is null) return (null, "定标报价不存在");

        var firstQty = rfq.EstFirstBatchQty > 0 ? rfq.EstFirstBatchQty : 1m;
        var items = new List<MesPurchaseItem>();
        foreach (var item in rfq.Items.OrderBy(x => x.LineNo))
        {
            var lines = quote.Lines.Where(l => l.RfqItemId == item.RfqItemId).ToList();
            var unitPrice = lines.Count == 0
                ? 0m
                : Math.Round(lines.Sum(l => ResolveUnitPrice(l.Tiers, l.UnitPrice, firstQty) * Math.Max(0.0001m, l.Quantity)), 4,
                    MidpointRounding.AwayFromZero);
            items.Add(new MesPurchaseItem
            {
                ProductName = item.MaterialName,
                Spec = BuildSpecText(item.SpecJson, item.Remark),
                Unit = item.Unit,
                Quantity = item.Quantity,
                UnitPrice = unitPrice,
                Amount = Math.Round(unitPrice * item.Quantity, 2, MidpointRounding.AwayFromZero),
                Remark = $"RFQ {rfq.RfqCode} 定标 · 供应商#{quote.SupplierId}",
            });
        }

        // 若定标报价只有一项询价行但含多条分项行，按行聚合后仍落成一条采购明细；
        // 若某询价行无分项行（仅落在 item 上），保持 0 价并由采购员复核。
        var order = await purchaseOrders.CreateAsync(new MesPurchaseOrder
        {
            SupplierId = rfq.AwardSupplierId.Value,
            ExpectedDelivery = rfq.RequiredDate,
            Remark = $"由询价单 {rfq.RfqCode} 定标转入（首单量 {firstQty:0.##}）",
            Items = items,
        }, userId);

        rfq.Status = "converted";
        rfq.ConvertedPurchaseOrderId = order.PurchaseId;
        rfq.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return (order, null);
    }

    public async Task<(RfqDetailDto? Rfq, string? Error)> CancelAsync(long rfqId, CancellationToken ct = default)
    {
        var rfq = await db.Rfqs.FirstOrDefaultAsync(x => x.RfqId == rfqId, ct);
        if (rfq is null) return (null, "询价单不存在");
        if (rfq.Status is "converted" or "cancelled") return (null, $"状态 {rfq.Status} 的询价单不可取消");
        rfq.Status = "cancelled";
        rfq.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return (await GetAsync(rfqId, ct), null);
    }

    // ── 内部工具 ───────────────────────────────────────────────────────
    private async Task<string> NextRfqCodeAsync(CancellationToken ct)
    {
        var prefix = $"RFQ-{DateTime.UtcNow:yyyyMMdd}-";
        var last = await db.Rfqs.AsNoTracking().Where(x => x.RfqCode.StartsWith(prefix))
            .OrderByDescending(x => x.RfqCode).Select(x => x.RfqCode).FirstOrDefaultAsync(ct);
        var seq = 1;
        if (last is not null && int.TryParse(last[prefix.Length..], out var n)) seq = n + 1;
        return $"{prefix}{seq:000}";
    }

    private async Task<Dictionary<long, string>> LoadUserNamesAsync(IEnumerable<long> userIds, CancellationToken ct)
    {
        var ids = userIds.Where(x => x > 0).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<long, string>();
        try
        {
            var users = await umc.GetBatchAsync(ids);
            return users.ToDictionary(u => u.UserId, u => string.IsNullOrWhiteSpace(u.NickName) ? u.UserName : u.NickName);
        }
        catch
        {
            return new Dictionary<long, string>();
        }
    }

    /// <summary>把规格快照 JSON（PLM 属性键值）拼成采购明细可读的 Spec 文本；非 JSON 时原样返回。</summary>
    public static string? BuildSpecText(string? specJson, string? fallback)
    {
        if (string.IsNullOrWhiteSpace(specJson) || specJson.Trim() is "{}" or "[]") return fallback;
        var raw = specJson.Trim();
        if (raw.StartsWith('{'))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(raw);
                var parts = new List<string>();
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    var val = prop.Value.ValueKind == System.Text.Json.JsonValueKind.String
                        ? prop.Value.GetString() : prop.Value.ToString();
                    if (!string.IsNullOrWhiteSpace(val)) parts.Add($"{prop.Name}：{val}");
                }
                if (parts.Count > 0) return string.Join("；", parts);
            }
            catch { /* 非合法 JSON → 当作纯文本 */ }
        }
        return raw;
    }
}
