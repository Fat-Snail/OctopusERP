using Microsoft.EntityFrameworkCore;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Services;

public sealed record RequisitionPriceInput(long ItemId, decimal UnitPrice);
public sealed record ConvertRequisitionRequest(long SupplierId, List<RequisitionPriceInput>? Prices);

/// <summary>采购申请：MRP 采购缺口的可审批载体，审批后转为草稿采购单。</summary>
public class PurchaseRequisitionService(MesDbContext db, PurchaseOrderService purchaseOrders)
{
    public async Task<List<MesPurchaseRequisition>> ListAsync(string? status, CancellationToken ct = default)
    {
        var q = db.PurchaseRequisitions.AsNoTracking().Include(x => x.Items).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        return await q.OrderByDescending(x => x.RequisitionId).Take(100).ToListAsync(ct);
    }

    public Task<MesPurchaseRequisition?> GetAsync(long id, CancellationToken ct = default) =>
        db.PurchaseRequisitions.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.RequisitionId == id, ct);

    public async Task<(MesPurchaseRequisition? Requisition, string? Error)> SubmitAsync(long id)
    {
        var pr = await db.PurchaseRequisitions.FirstOrDefaultAsync(x => x.RequisitionId == id);
        if (pr is null) return (null, "采购申请不存在");
        if (pr.Status != "draft") return (null, $"状态 {pr.Status} 的采购申请不能提交");
        pr.Status = "submitted";
        pr.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (pr, null);
    }

    public async Task<(MesPurchaseRequisition? Requisition, string? Error)> ApproveAsync(long id)
    {
        var pr = await db.PurchaseRequisitions.FirstOrDefaultAsync(x => x.RequisitionId == id);
        if (pr is null) return (null, "采购申请不存在");
        if (pr.Status != "submitted") return (null, "仅已提交的采购申请可审批");
        pr.Status = "approved";
        pr.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (pr, null);
    }

    public async Task<(MesPurchaseRequisition? Requisition, string? Error)> RejectAsync(long id)
    {
        var pr = await db.PurchaseRequisitions.FirstOrDefaultAsync(x => x.RequisitionId == id);
        if (pr is null) return (null, "采购申请不存在");
        if (pr.Status != "submitted") return (null, "仅已提交的采购申请可驳回");
        pr.Status = "rejected";
        pr.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (pr, null);
    }

    public async Task<(MesPurchaseOrder? PurchaseOrder, string? Error)> ConvertToPurchaseOrderAsync(
        long id, ConvertRequisitionRequest req, long userId, CancellationToken ct = default)
    {
        var pr = await db.PurchaseRequisitions.Include(x => x.Items).FirstOrDefaultAsync(x => x.RequisitionId == id, ct);
        if (pr is null) return (null, "采购申请不存在");
        if (pr.ConvertedPurchaseOrderId.HasValue)
        {
            var existing = await db.PurchaseOrders.Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.PurchaseId == pr.ConvertedPurchaseOrderId.Value, ct);
            return existing is null ? (null, "采购申请已转换但关联采购单不存在") : (existing, null);
        }
        if (pr.Status != "approved") return (null, "仅已审批的采购申请可转采购单");
        if (!await db.Suppliers.AnyAsync(x => x.SupplierId == req.SupplierId, ct))
            return (null, "供应商不存在");

        var prices = (req.Prices ?? []).GroupBy(x => x.ItemId).ToDictionary(g => g.Key, g => g.Last().UnitPrice);
        var items = pr.Items.Select(item => new MesPurchaseItem
        {
            ProductName = item.MaterialName,
            Spec = null,
            Unit = item.Unit,
            Quantity = item.Quantity,
            UnitPrice = prices.GetValueOrDefault(item.ItemId, 0m),
            Amount = item.Quantity * prices.GetValueOrDefault(item.ItemId, 0m),
            Remark = $"采购申请 {pr.RequisitionCode} / {item.MaterialCode}",
        }).ToList();
        var order = await purchaseOrders.CreateAsync(new MesPurchaseOrder
        {
            SupplierId = req.SupplierId,
            Remark = $"由采购申请 {pr.RequisitionCode} 转入",
            Items = items,
        }, userId);

        pr.Status = "converted";
        pr.ConvertedPurchaseOrderId = order.PurchaseId;
        pr.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return (order, null);
    }
}
