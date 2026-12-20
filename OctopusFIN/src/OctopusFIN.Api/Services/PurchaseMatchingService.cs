using Microsoft.EntityFrameworkCore;
using OctopusFIN.Api.Persistence;
using System.Text.Json;

namespace OctopusFIN.Api.Services;

public sealed record GoodsReceiptLine(
    long MesPurchaseItemId, string? ProductName, decimal OrderedQty, decimal ReceivedQty, decimal? UnitPrice);

public sealed record GoodsReceiptInput(
    long MesPurchaseOrderId, long? SupplierId, string? SupplierName, decimal Amount,
    DateTime? ReceivedAt, List<GoodsReceiptLine> Items);

public sealed record SupplierInvoiceLine(
    long MesPurchaseItemId, string? Description, decimal Quantity, decimal UnitPrice);

public sealed record SupplierInvoiceInput(
    string InvoiceNo, long MesPurchaseOrderId, long? SupplierId, string? SupplierName,
    DateTime? InvoiceDate, string? Currency, List<SupplierInvoiceLine> Items);

public sealed record MatchIssue(long MesPurchaseItemId, string Code, string Message);

/// <summary>采购三单匹配：以采购订单快照（收货单中的 orderedQty/unitPrice）、WMS 实收数和供应商发票行逐行比对。</summary>
public class PurchaseMatchingService(FinDbContext db, ApService apService)
{
    public async Task<(FinGoodsReceipt? Receipt, string? Error)> RecordReceiptAsync(
        GoodsReceiptInput input, CancellationToken ct = default)
    {
        if (input.MesPurchaseOrderId <= 0) return (null, "采购订单 ID 无效");
        if (input.Items is null || input.Items.Count == 0) return (null, "收货快照缺少采购明细");
        var existing = await db.GoodsReceipts.Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.MesPurchaseOrderId == input.MesPurchaseOrderId, ct);
        if (existing is not null)
        {
            // 部分收货事件可能乱序到达：累计实收不能倒退，只用不旧于当前快照的事件覆盖。
            var oldTotal = existing.Items.Sum(x => x.ReceivedQty);
            var newTotal = input.Items.Sum(x => x.ReceivedQty);
            if (newTotal < oldTotal - 0.0001m) return (existing, null);
            existing.SupplierId = input.SupplierId;
            existing.SupplierName = input.SupplierName ?? existing.SupplierName;
            existing.TotalAmount = input.Amount;
            existing.ReceivedAt = input.ReceivedAt ?? DateTime.UtcNow;
            db.GoodsReceiptItems.RemoveRange(existing.Items);
            existing.Items = input.Items.Select(x => new FinGoodsReceiptItem
            {
                MesPurchaseItemId = x.MesPurchaseItemId,
                ProductName = x.ProductName ?? $"采购行-{x.MesPurchaseItemId}",
                OrderedQty = x.OrderedQty,
                ReceivedQty = x.ReceivedQty,
                UnitPrice = x.UnitPrice,
            }).ToList();
            await db.SaveChangesAsync(ct);
            return (existing, null);
        }

        var receipt = new FinGoodsReceipt
        {
            MesPurchaseOrderId = input.MesPurchaseOrderId,
            SupplierId = input.SupplierId,
            SupplierName = input.SupplierName ?? "未知供应商",
            TotalAmount = input.Amount,
            ReceivedAt = input.ReceivedAt ?? DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
            Items = input.Items.Select(x => new FinGoodsReceiptItem
            {
                MesPurchaseItemId = x.MesPurchaseItemId,
                ProductName = x.ProductName ?? $"采购行-{x.MesPurchaseItemId}",
                OrderedQty = x.OrderedQty,
                ReceivedQty = x.ReceivedQty,
                UnitPrice = x.UnitPrice,
            }).ToList(),
        };
        db.GoodsReceipts.Add(receipt);
        await db.SaveChangesAsync(ct);
        return (receipt, null);
    }

    public async Task<List<FinGoodsReceipt>> ListReceiptsAsync(CancellationToken ct = default) =>
        await db.GoodsReceipts.AsNoTracking().Include(x => x.Items)
            .OrderByDescending(x => x.ReceiptId).Take(100).ToListAsync(ct);

    public Task<FinGoodsReceipt?> GetReceiptAsync(long id, CancellationToken ct = default) =>
        db.GoodsReceipts.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.ReceiptId == id, ct);

    public async Task<List<FinSupplierInvoice>> ListInvoicesAsync(string? status, CancellationToken ct = default)
    {
        var q = db.SupplierInvoices.AsNoTracking().Include(x => x.Items).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        return await q.OrderByDescending(x => x.SupplierInvoiceId).Take(100).ToListAsync(ct);
    }

    public Task<FinSupplierInvoice?> GetInvoiceAsync(long id, CancellationToken ct = default) =>
        db.SupplierInvoices.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.SupplierInvoiceId == id, ct);

    public async Task<(FinSupplierInvoice? Invoice, string? Error)> SubmitInvoiceAsync(
        SupplierInvoiceInput input, long userId, CancellationToken ct = default)
    {
        var invoiceNo = (input.InvoiceNo ?? "").Trim();
        if (invoiceNo.Length == 0) return (null, "供应商发票号不能为空");
        if (input.MesPurchaseOrderId <= 0) return (null, "采购订单 ID 无效");
        if (input.Items is null || input.Items.Count == 0) return (null, "发票明细不能为空");
        if (input.Items.Any(x => x.Quantity <= 0 || x.UnitPrice < 0))
            return (null, "发票行数量必须大于 0、单价不得为负");

        var existing = await db.SupplierInvoices.Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.InvoiceNo == invoiceNo, ct);
        if (existing is not null) return (existing, null);

        var receipt = await db.GoodsReceipts.AsNoTracking().Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.MesPurchaseOrderId == input.MesPurchaseOrderId, ct);
        if (receipt is null) return (null, $"采购订单 {input.MesPurchaseOrderId} 尚无完整收货记录，不能匹配发票");

        var invoice = new FinSupplierInvoice
        {
            InvoiceNo = invoiceNo,
            MesPurchaseOrderId = input.MesPurchaseOrderId,
            SupplierId = input.SupplierId ?? receipt.SupplierId,
            SupplierName = input.SupplierName ?? receipt.SupplierName,
            InvoiceDate = input.InvoiceDate ?? DateTime.UtcNow,
            Currency = input.Currency ?? receipt.Currency,
            Status = "pending",
            MatchResultJson = "[]",
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            Items = input.Items.Select(x => new FinSupplierInvoiceItem
            {
                MesPurchaseItemId = x.MesPurchaseItemId,
                Description = x.Description ?? $"采购行-{x.MesPurchaseItemId}",
                Quantity = x.Quantity,
                UnitPrice = x.UnitPrice,
                Amount = x.Quantity * x.UnitPrice,
            }).ToList(),
        };
        invoice.TotalAmount = invoice.Items.Sum(x => x.Amount);
        db.SupplierInvoices.Add(invoice);
        await db.SaveChangesAsync(ct);
        return await ReevaluateAsync(invoice, receipt, userId, ct);
    }

    /// <summary>分批收货导致累计实收变化或差异发票修正后，重新匹配；幂等，已生成 AP 时直接返回。</summary>
    public async Task<(FinSupplierInvoice? Invoice, string? Error)> RematchAsync(
        long supplierInvoiceId, long userId, CancellationToken ct = default)
    {
        var invoice = await db.SupplierInvoices.Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.SupplierInvoiceId == supplierInvoiceId, ct);
        if (invoice is null) return (null, "供应商发票不存在");
        if (invoice.ApInvoiceId.HasValue) return (invoice, null);
        var receipt = await db.GoodsReceipts.AsNoTracking().Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.MesPurchaseOrderId == invoice.MesPurchaseOrderId, ct);
        if (receipt is null) return (null, "该采购订单仍无收货记录");
        return await ReevaluateAsync(invoice, receipt, userId, ct);
    }

    /// <summary>财务对三单差异做例外审批并填明理由；保留原差异明细，不伪装成普通匹配成功。</summary>
    public async Task<(FinSupplierInvoice? Invoice, string? Error)> ApproveExceptionAsync(
        long supplierInvoiceId, string? reason, long userId, CancellationToken ct = default)
    {
        var invoice = await db.SupplierInvoices.Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.SupplierInvoiceId == supplierInvoiceId, ct);
        if (invoice is null) return (null, "供应商发票不存在");
        if (invoice.ApInvoiceId.HasValue) return (invoice, null);
        if (invoice.Status != "exception") return (null, "仅存在三单差异的发票需要例外审批");
        if (string.IsNullOrWhiteSpace(reason)) return (null, "例外审批必须填写原因");

        invoice.Status = "approved_exception";
        invoice.ExceptionReason = reason.Trim();
        invoice.ExceptionApprovedBy = userId;
        invoice.ExceptionApprovedAt = DateTime.UtcNow;
        var (ap, apError) = await apService.CreateFromMatchedInvoiceAsync(
            invoice.SupplierInvoiceId, invoice.InvoiceNo, invoice.MesPurchaseOrderId,
            invoice.SupplierId, invoice.SupplierName, invoice.TotalAmount, userId);
        if (ap is null) return (invoice, apError ?? "例外审批后生成应付失败");
        invoice.ApInvoiceId = ap.InvoiceId;
        await db.SaveChangesAsync(ct);
        return (invoice, null);
    }

    private async Task<(FinSupplierInvoice? Invoice, string? Error)> ReevaluateAsync(
        FinSupplierInvoice invoice, FinGoodsReceipt receipt, long userId, CancellationToken ct)
    {
        var issues = Evaluate(invoice.Items, receipt);
        invoice.MatchResultJson = JsonSerializer.Serialize(issues);
        if (issues.Count > 0)
        {
            invoice.Status = "exception";
            await db.SaveChangesAsync(ct);
            return (invoice, null);
        }

        invoice.Status = "matched";
        await db.SaveChangesAsync(ct);
        var (ap, apError) = await apService.CreateFromMatchedInvoiceAsync(
            invoice.SupplierInvoiceId, invoice.InvoiceNo, invoice.MesPurchaseOrderId,
            invoice.SupplierId, invoice.SupplierName, invoice.TotalAmount, userId);
        if (ap is null) return (invoice, apError ?? "匹配通过但生成应付失败");
        invoice.ApInvoiceId = ap.InvoiceId;
        await db.SaveChangesAsync(ct);
        return (invoice, null);
    }

    private static List<MatchIssue> Evaluate(IEnumerable<FinSupplierInvoiceItem> invoiceItems, FinGoodsReceipt receipt)
    {
        var issues = new List<MatchIssue>();
        var receiptLines = receipt.Items.ToDictionary(x => x.MesPurchaseItemId);
        foreach (var line in invoiceItems)
        {
            if (!receiptLines.TryGetValue(line.MesPurchaseItemId, out var gr))
            {
                issues.Add(new(line.MesPurchaseItemId, "no_receipt", "该发票行没有对应的采购收货行"));
                continue;
            }
            if (line.Quantity > gr.ReceivedQty + 0.0001m)
                issues.Add(new(line.MesPurchaseItemId, "qty_over_receipt",
                    $"发票数量 {line.Quantity} 超过已收数量 {gr.ReceivedQty}"));
            if (line.Quantity > gr.OrderedQty + 0.0001m)
                issues.Add(new(line.MesPurchaseItemId, "qty_over_order",
                    $"发票数量 {line.Quantity} 超过采购订单数量 {gr.OrderedQty}"));
            if (gr.UnitPrice.HasValue && Math.Abs(gr.UnitPrice.Value - line.UnitPrice) > 0.0001m)
                issues.Add(new(line.MesPurchaseItemId, "price_variance",
                    $"发票单价 {line.UnitPrice} 与采购单价 {gr.UnitPrice.Value} 不一致"));
        }
        return issues;
    }
}
