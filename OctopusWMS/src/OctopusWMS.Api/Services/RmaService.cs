using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// CB-29 跨境退货授权：RMA 生命周期 + 复用入库单做退货入库（StockType=return）。
/// 退货入库不计入可售，后续由 CB-30 质检分级决定二次上架去向。
/// </summary>
public class RmaService(WmsDbContext db, InboundService inbound)
{
    private static readonly string[] AllowedTransitions =
        ["estimated", "appointed", "shipped", "receiving", "received", "closed"];

    public async Task<object> GetListAsync(string? status, int pageNum, int pageSize)
    {
        var q = db.Rmas.AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status.Trim().ToLowerInvariant());
        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(x => x.CreatedAt)
            .Skip((pageNum - 1) * pageSize).Take(pageSize).ToListAsync();
        return new { rows, total };
    }

    public async Task<(WmsRma? rma, string? error)> CreateAsync(WmsRma req, long userId = 1)
    {
        if (req.WarehouseId <= 0) return (null, "仓库不能为空");
        if (req.Quantity <= 0) return (null, "退货数量必须大于 0");
        if (string.IsNullOrWhiteSpace(req.ProductName)) return (null, "商品名称不能为空");
        // 关联校验：原出库单号若填写，必须真实存在
        if (!string.IsNullOrWhiteSpace(req.OriginalOutboundCode)
            && !await db.OutboundOrders.AnyAsync(x => x.OutboundCode == req.OriginalOutboundCode.Trim()))
            return (null, $"原出库单 {req.OriginalOutboundCode} 不存在");
        var wh = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseId == req.WarehouseId);
        if (wh is null) return (null, "仓库不存在");
        if (string.IsNullOrWhiteSpace(req.ReturnCountryCode)) req.ReturnCountryCode = wh.CountryCode;
        if (string.IsNullOrWhiteSpace(req.ReturnAddress))
            req.ReturnAddress = $"{wh.WarehouseName}, {wh.Address ?? wh.CountryCode}";

        req.RmaNo = $"RMA-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}";
        req.Status = "estimated";
        req.CreatedAt = DateTime.UtcNow;
        db.Rmas.Add(req);
        await db.SaveChangesAsync();
        return (req, null);
    }

    public async Task<(WmsRma? rma, string? error)> TransitionAsync(long id, string toStatus, string? note = null)
    {
        var rma = await db.Rmas.FirstOrDefaultAsync(x => x.RmaId == id);
        if (rma is null) return (null, "RMA 不存在");
        if (!AllowedTransitions.Contains(toStatus)) return (null, $"非法状态 {toStatus}");
        if (toStatus == "closed") rma.ClosedAt = DateTime.UtcNow;
        rma.Status = toStatus;
        if (!string.IsNullOrWhiteSpace(note)) rma.Note = note;
        await db.SaveChangesAsync();
        return (rma, null);
    }

    public async Task<(WmsRma? rma, string? error)> AppointAsync(long id, DateTime at, string? carrier, string? trackingNo)
    {
        var (rma, error) = await TransitionAsync(id, "appointed");
        if (error != null || rma is null) return (rma, error);
        rma.AppointmentAt = at;
        rma.Carrier = carrier;
        rma.ReturnTrackingNo = trackingNo;
        await db.SaveChangesAsync();
        return (rma, null);
    }

    /// <summary>
    /// 退货入库：复用 InboundService 生成入库单并过账到 return 库存（非可售）。
    /// 幂等：已生成入库单的 RMA 不再重复创建。
    /// </summary>
    public async Task<(WmsRma? rma, string? error)> ReceiveAsync(long id, decimal? receivedQty = null, long userId = 1)
    {
        var rma = await db.Rmas.FirstOrDefaultAsync(x => x.RmaId == id);
        if (rma is null) return (null, "RMA 不存在");
        if (!string.IsNullOrWhiteSpace(rma.InboundCode)) return (rma, null); // 幂等
        if (rma.Status is "received" or "closed") return (null, "RMA 已完成入库");

        // 退货地址对应的本地仓即退货入库仓
        var inboundOrder = await inbound.CreateAsync(new WmsInboundOrder
        {
            InboundType = "return", WarehouseId = rma.WarehouseId, StockType = "return",
            Supplier = rma.Carrier, Remark = $"RMA {rma.RmaNo} 退货入库（原单 {rma.OriginalOutboundCode ?? "—"}）",
            Items = new List<WmsInboundItem>
            {
                new()
                {
                    PlmProductId = rma.PlmProductId, ProductName = rma.ProductName,
                    Spec = rma.SkuCode, ExpectedQty = rma.Quantity,
                    ReceivedQty = receivedQty ?? rma.Quantity,
                },
            },
        }, userId);

        // 直接确认收货，过账到 return 库存（不进可售）
        var item = inboundOrder.Items.First();
        await inbound.ReceiveAsync(inboundOrder.InboundId,
            [(item.ItemId, item.ReceivedQty, null)], userId);

        rma.InboundId = inboundOrder.InboundId;
        rma.InboundCode = inboundOrder.InboundCode;
        rma.Status = "received";
        await db.SaveChangesAsync();
        return (rma, null);
    }
}
