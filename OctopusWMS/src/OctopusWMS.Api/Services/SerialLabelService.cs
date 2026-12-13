using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public record RegisterSerialRequest(
    string SerialNo, long PlmProductId, string ProductName, string ProductCode,
    long WarehouseId, string? StockType, string? BatchNo, DateTime? ExpiryDate);

public record CreateLabelOrderRequest(
    string LabelType, long WarehouseId, long PlmProductId, string ProductName,
    string? FromFnsku, string ToFnsku, int Quantity);

/// <summary>
/// CB-12 序列号追溯 + 贴标/换标作业：按 FEFO（效期优先）选取序列号执行贴标，
/// 换标只改 FNSKU 与状态，不动库存数量与 StockType。
/// </summary>
public class SerialLabelService(WmsDbContext db)
{
    public async Task<object> GetSerialsAsync(string? productCode, string? status)
    {
        var q = db.SerialNumbers.AsQueryable();
        if (!string.IsNullOrWhiteSpace(productCode)) q = q.Where(x => x.ProductCode == productCode);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderBy(x => x.SerialId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<object> GetOrdersAsync()
    {
        var rows = await db.LabelingOrders.OrderByDescending(x => x.LabelOrderId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsSerialNumber? Item, string? Error)> RegisterAsync(RegisterSerialRequest req)
    {
        var no = req.SerialNo?.Trim();
        if (string.IsNullOrWhiteSpace(no)) return (null, "序列号不能为空");
        if (await db.SerialNumbers.AnyAsync(x => x.SerialNo == no)) return (null, $"序列号 {no} 已存在");
        var item = new WmsSerialNumber
        {
            SerialNo = no, PlmProductId = req.PlmProductId, ProductName = req.ProductName,
            ProductCode = req.ProductCode, WarehouseId = req.WarehouseId,
            StockType = string.IsNullOrWhiteSpace(req.StockType) ? StockTypes.DutyPaid : req.StockType!,
            BatchNo = req.BatchNo, ExpiryDate = req.ExpiryDate, Status = "unlabeled",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.SerialNumbers.Add(item);
        await db.SaveChangesAsync();
        return (item, null);
    }

    public async Task<(WmsLabelingOrder? Order, string? Error)> CreateOrderAsync(CreateLabelOrderRequest req)
    {
        var type = req.LabelType?.Trim().ToLowerInvariant();
        if (type is not ("label" or "relabel")) return (null, "作业类型只能是 label / relabel");
        if (string.IsNullOrWhiteSpace(req.ToFnsku)) return (null, "目标 FNSKU 不能为空");
        if (req.Quantity <= 0) return (null, "数量必须大于 0");
        if (type == "relabel" && string.IsNullOrWhiteSpace(req.FromFnsku)) return (null, "换标必须指定原 FNSKU");
        var order = new WmsLabelingOrder
        {
            LabelOrderNo = $"LB-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}",
            LabelType = type!, WarehouseId = req.WarehouseId, PlmProductId = req.PlmProductId,
            ProductName = req.ProductName, FromFnsku = req.FromFnsku, ToFnsku = req.ToFnsku.Trim(),
            Quantity = req.Quantity, Status = "draft", CreatedAt = DateTime.UtcNow,
        };
        db.LabelingOrders.Add(order);
        await db.SaveChangesAsync();
        return (order, null);
    }

    /// <summary>执行作业：按效期优先选中序列号并贴上目标 FNSKU；数量不足时整单拒绝。</summary>
    public async Task<(object? Result, string? Error)> ExecuteAsync(long orderId)
    {
        var order = await db.LabelingOrders.FindAsync(orderId);
        if (order is null) return (null, "作业单不存在");
        if (order.Status == "done") return (null, "作业单已完成");
        if (order.Status == "cancelled") return (null, "作业单已取消");

        var q = db.SerialNumbers.Where(x => x.WarehouseId == order.WarehouseId && x.PlmProductId == order.PlmProductId);
        q = order.LabelType == "relabel"
            ? q.Where(x => x.Fnsku == order.FromFnsku)
            : q.Where(x => x.Fnsku == null || x.Fnsku == "");
        var candidates = await q.OrderBy(x => x.ExpiryDate ?? DateTime.MaxValue).ThenBy(x => x.SerialId)
            .Take(order.Quantity).ToListAsync();
        if (candidates.Count < order.Quantity) return (null, $"可用序列号不足：需要 {order.Quantity}，仅 {candidates.Count}");

        foreach (var s in candidates)
        {
            s.Fnsku = order.ToFnsku;
            s.Status = order.LabelType == "relabel" ? "relabeled" : "labeled";
            s.UpdatedAt = DateTime.UtcNow;
        }
        order.ProcessedQty = candidates.Count;
        order.Status = "done";
        order.CompletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (new { order.LabelOrderNo, processed = candidates.Count, serialNos = candidates.Select(x => x.SerialNo) }, null);
    }
}
