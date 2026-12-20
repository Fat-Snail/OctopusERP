using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Services;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>
/// FR-07 售后流程状态机：退款 / 退货 / 换货 / 补发四种类型的完整流转，
/// 并与订单状态、库存账、财务凭证号联动。每次状态变更写 oms_after_sale_audit 追加审计。
/// </summary>
public class AfterSaleService(OmsDbContext db, UmcUserService umc)
{
    private static readonly string[] AllowedTypes = ["refund", "return", "exchange", "supplement"];

    /// <summary>
    /// FR-07/CB-29 状态机：pending → approved → processing → completed。
    /// 退货类在 receiving（WMS 退货入库）后完成；换货类在 replaced（换出）后完成。
    /// </summary>
    private static readonly Dictionary<string, string[]> Transitions = new()
    {
        ["pending"] = ["approved", "rejected", "cancelled"],
        ["approved"] = ["processing", "rejected", "cancelled"],
        ["processing"] = ["receiving", "replaced", "completed", "cancelled"],
        ["receiving"] = ["completed", "cancelled"],
        ["replaced"] = ["completed", "cancelled"],
        ["rejected"] = [],
        ["cancelled"] = [],
        ["completed"] = [],
    };

    public async Task<List<OmsAfterSale>> GetListAsync(string? status, string? type)
    {
        var q = db.AfterSales.Include(x => x.Items).AsQueryable();
        if (!string.IsNullOrEmpty(status)) q = q.Where(x => x.Status == status);
        if (!string.IsNullOrEmpty(type)) q = q.Where(x => x.AfterSaleType == type);
        var rows = await q.OrderByDescending(x => x.CreatedAt).ToListAsync();
        await umc.FillOperatorsAsync(rows);
        return rows;
    }

    public async Task<OmsAfterSale?> GetAsync(long id)
    {
        var row = await db.AfterSales.Include(x => x.Items).FirstOrDefaultAsync(x => x.AfterSaleId == id);
        if (row is not null) await umc.FillOperatorsAsync([row]);
        return row;
    }

    public async Task<List<OmsAfterSaleAudit>> AuditAsync(long id) =>
        await db.AfterSaleAudits.Where(x => x.AfterSaleId == id)
            .OrderByDescending(x => x.AuditId).Take(100).ToListAsync();

    public async Task<(OmsAfterSale? Row, string? Error)> SetFinanceVoucherAsync(long id, string voucherNo)
    {
        var row = await db.AfterSales.FindAsync(id);
        if (row is null) return (null, "售后单不存在");
        row.FinanceVoucherNo = voucherNo;
        await db.SaveChangesAsync();
        return (row, null);
    }

    public async Task<(OmsAfterSale? row, string? error)> CreateAsync(
        long orderId, string type, decimal amount, string reason, string? note, long createdBy,
        List<AfterSaleItemInput>? items = null)
    {
        type = (type ?? "").Trim().ToLowerInvariant();
        if (!AllowedTypes.Contains(type)) return (null, "售后类型必须是 refund/return/exchange/supplement");

        var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.OrderId == orderId);
        if (order == null) return (null, "订单不存在");
        if (amount < 0) return (null, "金额不能为负");
        if (type is "refund" or "return")
        {
            if (amount <= 0) return (null, "退款/退货金额必须 > 0");
            if (amount > order.PaidAmount) return (null, $"金额不能超过已付款 {order.PaidAmount}");
        }
        else if (type == "supplement" && amount != 0)
        {
            return (null, "补发金额必须为 0");
        }
        // 换货允许金额为 0（不涉及退款）
        if (items != null && items.Count > 0)
        {
            var orderSkus = order.Items.Select(i => i.ChannelSkuCode)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (items.Any(i => !orderSkus.Contains(i.ChannelSkuCode)))
                return (null, "售后明细包含订单中不存在的 SKU");
            if (items.Any(i => i.Quantity <= 0)) return (null, "售后明细数量必须 > 0");
        }

        var row = new OmsAfterSale
        {
            AfterSaleNo = $"AS-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}",
            OrderId = orderId,
            AfterSaleType = type,
            Amount = amount,
            Reason = reason,
            CustomerNote = note,
            Status = "pending",
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow,
        };
        if (items != null)
        {
            foreach (var it in items)
            {
                var oi = order.Items.FirstOrDefault(x =>
                    x.ChannelSkuCode.Equals(it.ChannelSkuCode, StringComparison.OrdinalIgnoreCase));
                row.Items.Add(new OmsAfterSaleItem
                {
                    OrderItemId = oi?.ItemId,
                    ChannelSkuCode = it.ChannelSkuCode,
                    PlmProductId = oi?.PlmProductId,
                    ProductName = oi?.ProductName ?? it.ChannelSkuCode,
                    Quantity = it.Quantity,
                    Amount = it.Amount,
                });
            }
        }
        db.AfterSales.Add(row);
        await db.SaveChangesAsync();
        await WriteAudit(row, "pending", "create", null, "发起售后");
        return (row, null);
    }

    public Task<(OmsAfterSale? row, string? error)> ApproveAsync(long id, string? operatorNote, string? operatorName = null) =>
        TransitionAsync(id, "approved", "approve", operatorNote, operatorName);

    public Task<(OmsAfterSale? row, string? error)> RejectAsync(long id, string? operatorNote, string? operatorName = null) =>
        TransitionAsync(id, "rejected", "reject", operatorNote, operatorName);

    public Task<(OmsAfterSale? row, string? error)> StartProcessingAsync(long id, string? operatorNote, string? operatorName = null) =>
        TransitionAsync(id, "processing", "start_processing", operatorNote, operatorName);

    public Task<(OmsAfterSale? row, string? error)> CancelAsync(long id, string? operatorNote, string? operatorName = null) =>
        TransitionAsync(id, "cancelled", "cancel", operatorNote, operatorName);

    /// <summary>CB-29：退货类售后单在 WMS 退货入库后进入 receiving，并登记 RMA 单号。</summary>
    public async Task<(OmsAfterSale? row, string? error)> MarkReceivingAsync(
        long id, string? rmaNo = null, string? operatorNote = null, string? operatorName = null)
    {
        var (row, error) = await TransitionAsync(id, "receiving", "receiving", operatorNote, operatorName);
        if (error == null && row != null && !string.IsNullOrWhiteSpace(rmaNo))
        {
            row.WmsRmaNo = rmaNo.Trim();
            await db.SaveChangesAsync();
        }
        return (row, error);
    }

    /// <summary>CB-29：换货类售后单换出后进入 replaced，并登记出库单号。</summary>
    public async Task<(OmsAfterSale? row, string? error)> MarkReplacedAsync(
        long id, long? wmsOutboundOrderId = null, string? operatorNote = null, string? operatorName = null)
    {
        var (row, error) = await TransitionAsync(id, "replaced", "replaced", operatorNote, operatorName);
        if (error == null && row != null && wmsOutboundOrderId.HasValue)
        {
            row.WmsOutboundOrderId = wmsOutboundOrderId;
            await db.SaveChangesAsync();
        }
        return (row, error);
    }

    public async Task<(OmsAfterSale? row, string? error)> CompleteAsync(
        long id, string? financeVoucherNo = null, long? wmsOutboundOrderId = null,
        string? operatorNote = null, string? operatorName = null)
    {
        var (row, error) = await TransitionAsync(id, "completed", "complete", operatorNote, operatorName);
        if (error != null || row == null) return (row, error);

        // 财务凭证号：退款/退货类允许登记；其他类型忽略
        if (!string.IsNullOrWhiteSpace(financeVoucherNo) && row.AfterSaleType is "refund" or "return")
            row.FinanceVoucherNo = financeVoucherNo.Trim();
        if (wmsOutboundOrderId.HasValue && row.AfterSaleType is "exchange" or "supplement")
            row.WmsOutboundOrderId = wmsOutboundOrderId;

        await ApplyTypeEffectsAsync(row);
        await db.SaveChangesAsync();
        return (row, null);
    }

    private async Task<(OmsAfterSale? row, string? error)> TransitionAsync(
        long id, string toStatus, string action, string? operatorNote, string? operatorName)
    {
        var row = await db.AfterSales.Include(x => x.Items).FirstOrDefaultAsync(x => x.AfterSaleId == id);
        if (row == null) return (null, "售后单不存在");
        var from = row.Status;
        if (!Transitions.TryGetValue(from, out var allowed) || !allowed.Contains(toStatus))
            return (null, $"状态 {from} 不能流转到 {toStatus}");

        row.Status = toStatus;
        if (toStatus == "approved") row.ApprovedAt = DateTime.UtcNow;
        if (toStatus == "completed") row.CompletedAt = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(operatorNote)) row.OperatorNote = operatorNote;
        await db.SaveChangesAsync();
        await WriteAudit(row, from, action, operatorNote, operatorName ?? "system");
        return (row, null);
    }

    /// <summary>按售后类型联动订单/库存/WMS：退款改订单状态，退货回补库存，换货/补发扣减库存。</summary>
    private async Task ApplyTypeEffectsAsync(OmsAfterSale row)
    {
        var order = await db.Orders.Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == row.OrderId);
        if (order == null) return;

        switch (row.AfterSaleType)
        {
            case "refund":
                // 全额退款才把订单置 refunded；部分退款仅保留凭证号，订单状态不变
                if (order.PaidAmount > 0 && row.Amount >= order.PaidAmount)
                {
                    order.Status = "refunded";
                    order.UpdatedAt = DateTime.UtcNow;
                }
                break;

            case "return":
                // 退货：库存回补（按售后明细把数量加回可售库存）
                foreach (var it in row.Items)
                    await AdjustStockAsync(it.ChannelSkuCode, (int)Math.Ceiling(it.Quantity));
                if (order.PaidAmount > 0 && row.Amount >= order.PaidAmount)
                {
                    order.Status = "refunded";
                    order.UpdatedAt = DateTime.UtcNow;
                }
                break;

            case "exchange":
            case "supplement":
                // 换货/补发：新发出商品扣减可售库存（若库存账有此 SKU）
                foreach (var it in row.Items)
                    await AdjustStockAsync(it.ChannelSkuCode, -(int)Math.Ceiling(it.Quantity));
                break;
        }
    }

    /// <summary>调整库存账的 AvailableQty（delta 可正可负）；库存账中无此 SKU 时跳过，不阻断售后。</summary>
    private async Task AdjustStockAsync(string skuCode, int delta)
    {
        if (delta == 0) return;
        var rows = await db.InventoryStocks.Where(s => s.ChannelSkuCode == skuCode).ToListAsync();
        foreach (var stock in rows)
        {
            stock.AvailableQty = Math.Max(0, stock.AvailableQty + delta);
            stock.UpdatedAt = DateTime.UtcNow;
        }
    }

    private async Task WriteAudit(OmsAfterSale row, string from, string action, string? note, string? op)
    {
        db.AfterSaleAudits.Add(new OmsAfterSaleAudit
        {
            AfterSaleId = row.AfterSaleId,
            FromStatus = from,
            ToStatus = row.Status,
            Action = action,
            Operator = op ?? "system",
            Note = note,
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    }
}

public record AfterSaleItemInput(string ChannelSkuCode, decimal Quantity, decimal Amount = 0);
