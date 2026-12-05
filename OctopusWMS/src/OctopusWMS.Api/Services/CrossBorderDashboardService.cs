using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// CB-36 跨境工作台：五个区块聚合。
/// ① 在途头程（已发运未收货 + 调拨在途）
/// ② 清关异常（扣关/查验异常单 + 轨迹告警）
/// ③ 库龄分桶（0-30 / 31-60 / 61-90 / 90+ 天）
/// ④ 履约时效（出库处理时长 vs 承诺天数，含已妥投）
/// ⑤ 渠道库存概览（复用 CB-13 视图口径）。
/// 全部只读聚合，不写库；库存状态一律复用 StockTypes 口径。
/// </summary>
public class CrossBorderDashboardService(WmsDbContext db, CrossBorderStockService stock)
{
    private static readonly string[] InTransitHeadwayStatuses = ["departed", "in_transit"];

    public async Task<DashboardResponse> GetAsync()
    {
        var now = DateTime.UtcNow;

        // ① 在途头程：已发运头程件数 + 调拨在途数量
        var headwayQty = await (from h in db.HeadwayShipments
                                join i in db.HeadwayItems on h.ShipmentId equals i.ShipmentId
                                where InTransitHeadwayStatuses.Contains(h.Status)
                                group i by h.ShipmentId into g
                                select g.Sum(x => x.Quantity)).ToListAsync();
        var transferQty = await db.Transfers.Where(x => x.Status == "in_transit")
            .Select(x => x.Quantity).ToListAsync();
        var headwayBlock = new HeadwayInTransit(
            Shipments: headwayQty.Count,
            Quantity: headwayQty.Sum() + transferQty.Sum(),
            TransferCount: transferQty.Count);

        // ② 清关异常 + 轨迹告警
        var clearanceOpen = await db.ClearanceExceptions.CountAsync(x => x.Status == "open");
        var clearanceCritical = await db.ClearanceExceptions.CountAsync(x => x.Status == "open" && x.Severity == "critical");
        var alertOpen = await db.TrackingAlerts.CountAsync(x => x.Status == "open");
        var alertCritical = await db.TrackingAlerts.CountAsync(x => x.Status == "open" && x.Severity == "critical");
        var exceptionBlock = new ExceptionAlerts(
            ClearanceOpen: clearanceOpen, ClearanceCritical: clearanceCritical,
            TrackingAlertOpen: alertOpen, TrackingAlertCritical: alertCritical,
            Total: clearanceOpen + alertOpen);

        // ③ 库龄分桶：FirstReceivedAt 缺失时退回 UpdatedAt。
        var invAges = await db.Inventories
            .Select(x => new { x.Quantity, Start = x.FirstReceivedAt ?? x.UpdatedAt })
            .ToListAsync();
        var buckets = new List<AgeBucket>
        {
            new("0-30", 0, 0), new("31-60", 0, 0), new("61-90", 0, 0), new("90+", 0, 0),
        };
        foreach (var inv in invAges)
        {
            var days = (now - inv.Start).TotalDays;
            var idx = days <= 30 ? 0 : days <= 60 ? 1 : days <= 90 ? 2 : 3;
            var b = buckets[idx];
            buckets[idx] = b with { SkuCount = b.SkuCount + 1, Quantity = b.Quantity + inv.Quantity };
        }

        // ④ 履约时效：出库处理时长（CreatedAt→ShippedAt）与承诺天数对比，妥投单另计全程
        var shipped = await db.OutboundOrders.Where(x => x.ShippedAt.HasValue)
            .Select(x => new { x.CreatedAt, x.ShippedAt, x.DeliveredAt, x.PromiseDays })
            .ToListAsync();
        var processed = shipped.Select(x => (x.ShippedAt!.Value - x.CreatedAt).TotalDays).ToList();
        var delivered = shipped.Where(x => x.DeliveredAt.HasValue).ToList();
        var onTime = delivered.Count(x => (x.DeliveredAt!.Value - x.CreatedAt).TotalDays <= x.PromiseDays);
        var timeliness = new FulfillmentTimeliness(
            ShippedOrders: shipped.Count,
            DeliveredOrders: delivered.Count,
            OnTimeDeliveries: onTime,
            LateDeliveries: delivered.Count - onTime,
            AvgProcessDays: processed.Count == 0 ? 0 : Math.Round(processed.Average(), 2),
            AvgDeliveryDays: delivered.Count == 0 ? 0 : Math.Round(delivered.Average(x => (x.DeliveredAt!.Value - x.CreatedAt).TotalDays), 2));

        // ⑤ 渠道库存概览：直接复用 CB-13 视图口径
        var rows = await stock.GetRowsAsync(null, null, null, null);

        return new DashboardResponse(headwayBlock, exceptionBlock, buckets, timeliness, rows);
    }
}

public record HeadwayInTransit(int Shipments, decimal Quantity, int TransferCount);
public record ExceptionAlerts(int ClearanceOpen, int ClearanceCritical, int TrackingAlertOpen, int TrackingAlertCritical, int Total);
public record AgeBucket(string Label, int SkuCount, decimal Quantity);
public record FulfillmentTimeliness(int ShippedOrders, int DeliveredOrders, int OnTimeDeliveries, int LateDeliveries, double AvgProcessDays, double AvgDeliveryDays);
public record DashboardResponse(
    HeadwayInTransit HeadwayInTransit,
    ExceptionAlerts Exceptions,
    List<AgeBucket> InventoryAge,
    FulfillmentTimeliness Fulfillment,
    List<CrossBorderStockRow> StockOverview);
