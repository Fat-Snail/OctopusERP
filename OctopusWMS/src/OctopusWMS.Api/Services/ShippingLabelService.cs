using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.CrossBorder;
using OctopusWMS.Api.Persistence;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

/// <summary>
/// CB-21 国际面单：出库后调用 IShippingProvider（仿真/实模式由 DI 决定）生成 tracking，
/// 随单写入报关快照；面单与出库单一一对应（唯一索引 OutboundId 兜底）。
/// </summary>
public class ShippingLabelService(WmsDbContext db, IShippingProvider shipping, OutboundCustomsInfoService customsInfo)
{
    public async Task<object> GetListAsync(string? status, int pageNum, int pageSize, string? rules = null)
    {
        var q = db.ShippingLabels.AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        q = WmsFilterSpecs.Apply(q, rules);
        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(x => x.LabelId)
            .Skip((pageNum - 1) * pageSize).Take(pageSize).ToListAsync();
        return new { rows, total };
    }

    public async Task<WmsShippingLabel?> GetByOutboundAsync(long outboundId)
        => await db.ShippingLabels.FirstOrDefaultAsync(x => x.OutboundId == outboundId);

    /// <summary>为已出库单生成面单；重复生成返回已有面单（幂等）。</summary>
    public async Task<(WmsShippingLabel? Label, string? Error)> CreateAsync(long outboundId)
    {
        var order = await db.OutboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OutboundId == outboundId);
        if (order is null) return (null, "出库单不存在");
        if (order.Status != "shipped") return (null, "仅已出库单可生成国际面单");

        var existing = await GetByOutboundAsync(outboundId);
        if (existing != null) return (existing, null);

        // 阶段 2 收尾：目的国 / 实重 / 申报快照统一走外挂服务读取（外挂优先、回退主表）
        var customs = await customsInfo.GetForOrderAsync(order);
        var country = customs.DestinationCountry ?? "CN";
        var weight = customs.PackageWeight > 0 ? customs.PackageWeight : order.Items.Sum(x => x.ShippedQty) * 0.5m;
        var request = new ShippingRequest(order.OutboundCode, country, weight,
            (await db.Warehouses.FindAsync(order.WarehouseId))?.WarehouseCode ?? "WH-001");
        var label = await shipping.CreateLabelAsync(request);

        var entity = new WmsShippingLabel
        {
            LabelNo = $"LBL-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}",
            OutboundId = order.OutboundId,
            OutboundCode = order.OutboundCode,
            TrackingNo = label.TrackingNo,
            Carrier = label.Carrier,
            LabelUrl = label.LabelUrl,
            CustomsDocsJson = string.IsNullOrWhiteSpace(customs.DeclareInfoJson) ? "{}" : customs.DeclareInfoJson,
            DestinationCountry = country,
            Status = "in_transit",
            ShippedAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
        };
        db.ShippingLabels.Add(entity);
        await db.SaveChangesAsync();
        return (entity, null);
    }

    /// <summary>CB-42 轨迹回传：仿真模式下把面单状态推进到 delivered。</summary>
    public async Task<(WmsShippingLabel? Label, string? Error)> AdvanceTrackingAsync(long labelId, string status)
    {
        var label = await db.ShippingLabels.FindAsync(labelId);
        if (label is null) return (null, "面单不存在");
        var allowed = new[] { "in_transit", "delivered", "exception" };
        if (!allowed.Contains(status)) return (null, $"非法轨迹状态：{status}");
        label.Status = status;
        if (status == "delivered") label.DeliveredAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (label, null);
    }
}
