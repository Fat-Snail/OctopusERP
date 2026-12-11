using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>CB-07 头程运输单：海/空/铁/卡运输单 + 严格状态机。</summary>
public class HeadwayService(WmsDbContext db)
{
    private static readonly Dictionary<string, string[]> Transitions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["planned"] = new[] { "departed", "cancelled" },
        ["departed"] = new[] { "in_transit", "cancelled" },
        ["in_transit"] = new[] { "arrived" },
        ["arrived"] = new[] { "customs" },
        ["customs"] = new[] { "closed" },
        ["closed"] = Array.Empty<string>(),
        ["cancelled"] = Array.Empty<string>(),
    };

    public static IReadOnlyDictionary<string, string[]> AllowedTransitions => Transitions;

    public async Task<object> GetListAsync(string? status, string? transportMode, string? keyword)
    {
        var q = db.HeadwayShipments.Include(x => x.Items).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(x => x.Status == status.Trim().ToLowerInvariant());
        if (!string.IsNullOrWhiteSpace(transportMode))
            q = q.Where(x => x.TransportMode == transportMode.Trim().ToLowerInvariant());
        if (!string.IsNullOrWhiteSpace(keyword))
            q = q.Where(x => x.ShipmentNo.Contains(keyword) || (x.BlNo != null && x.BlNo.Contains(keyword))
                          || (x.Carrier != null && x.Carrier.Contains(keyword)));
        var list = await q.OrderByDescending(x => x.CreatedAt).ToListAsync();
        return new { rows = list, total = list.Count };
    }

    public async Task<WmsHeadwayShipment?> GetByIdAsync(long id) =>
        await db.HeadwayShipments.Include(x => x.Items).FirstOrDefaultAsync(x => x.ShipmentId == id);

    public async Task<WmsHeadwayShipment> CreateAsync(WmsHeadwayShipment req)
    {
        req.ShipmentId = 0;
        req.ShipmentNo = $"HW-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}";
        req.Status = "planned";
        req.CreatedAt = DateTime.UtcNow;
        req.TransportMode = string.IsNullOrWhiteSpace(req.TransportMode) ? "sea" : req.TransportMode.Trim().ToLowerInvariant();
        // FIX-07：头程贸易术语规范化，非法值兜底 DDP。
        req.Incoterm = Incoterms.IsValid(req.Incoterm) ? Incoterms.Normalize(req.Incoterm) : Incoterms.Ddp;
        // FIX-09：头程库存属性为在途权威来源；未声明/非法显式归 unknown，不默认完税。
        req.StockType = StockTypes.IsValid(req.StockType) ? StockTypes.Normalize(req.StockType) : StockTypes.Unknown;
        foreach (var item in req.Items) item.ItemId = 0;
        db.HeadwayShipments.Add(req);
        await db.SaveChangesAsync();
        return req;
    }

    /// <summary>状态流转；非法跃迁返回错误，不落库。</summary>
    public async Task<(WmsHeadwayShipment? Shipment, string? Error)> TransitionAsync(long id, string target)
    {
        var shipment = await db.HeadwayShipments.Include(x => x.Items).FirstOrDefaultAsync(x => x.ShipmentId == id);
        if (shipment is null) return (null, "运输单不存在");
        var next = (target ?? "").Trim().ToLowerInvariant();
        if (!Transitions.TryGetValue(shipment.Status, out var allowed) || !allowed.Contains(next))
            return (null, $"不允许从 {shipment.Status} 流转到 {target}");
        shipment.Status = next;
        await db.SaveChangesAsync();
        return (shipment, null);
    }

    public async Task<(WmsHeadwayShipment? Shipment, string? Error)> UpdateAsync(long id, WmsHeadwayShipment req)
    {
        var shipment = await db.HeadwayShipments.Include(x => x.Items).FirstOrDefaultAsync(x => x.ShipmentId == id);
        if (shipment is null) return (null, "运输单不存在");
        if (shipment.Status is not ("planned" or "departed")) return (null, "仅在计划/已发运状态可编辑");

        shipment.TransportMode = req.TransportMode.Trim().ToLowerInvariant();
        shipment.Incoterm = Incoterms.IsValid(req.Incoterm) ? Incoterms.Normalize(req.Incoterm) : Incoterms.Ddp;
        // FIX-09：编辑时同样规范化库存属性，未声明归 unknown。
        shipment.StockType = StockTypes.IsValid(req.StockType) ? StockTypes.Normalize(req.StockType) : StockTypes.Unknown;
        shipment.OriginWarehouseId = req.OriginWarehouseId;
        shipment.DestinationWarehouseId = req.DestinationWarehouseId;
        shipment.Carrier = req.Carrier;
        shipment.VesselOrFlight = req.VesselOrFlight;
        shipment.BlNo = req.BlNo;
        shipment.PackingListNo = req.PackingListNo;
        shipment.PackageCount = req.PackageCount;
        shipment.GrossWeight = req.GrossWeight;
        shipment.DepartureAt = req.DepartureAt;
        shipment.Eta = req.Eta;
        shipment.Remark = req.Remark;

        db.HeadwayItems.RemoveRange(shipment.Items);
        shipment.Items = req.Items.Select(i => new WmsHeadwayItem
        {
            PlmProductId = i.PlmProductId, ProductName = i.ProductName,
            Quantity = i.Quantity, PackageCount = i.PackageCount,
        }).ToList();
        await db.SaveChangesAsync();
        return (shipment, null);
    }

    public async Task<string?> DeleteAsync(long id)
    {
        var shipment = await db.HeadwayShipments.FindAsync(id);
        if (shipment is null) return "运输单不存在";
        if (shipment.Status is not ("planned" or "cancelled")) return "仅在计划/已取消状态可删除";
        db.HeadwayShipments.Remove(shipment);
        await db.SaveChangesAsync();
        return null;
    }
}
