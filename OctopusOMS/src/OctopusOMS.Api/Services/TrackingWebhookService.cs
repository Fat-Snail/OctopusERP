using Microsoft.EntityFrameworkCore;
using OctopusOMS.Api.Channels;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>WMS → OMS 物流轨迹回执（CB-22）。</summary>
public record WmsTrackingWebhook(
    long LabelId,
    string TrackingNo,
    string? Carrier,
    string? DestinationCountry,
    string Status,
    string? ExceptionType,
    DateTime EventAt);

/// <summary>
/// CB-22 轨迹接收：按 (WmsLabelId, Status, EventAt) 幂等落库；
/// 匹配到订单后更新 TrackingStatus 并通过渠道适配器回传平台（仿真默认成功）。
/// </summary>
public class TrackingWebhookService(
    OmsDbContext db,
    ChannelAdapterFactory factory,
    ILogger<TrackingWebhookService> logger)
{
    public async Task<(OmsTrackingEvent? Event, bool Created, string? Error)> ReceiveAsync(WmsTrackingWebhook req)
    {
        if (string.IsNullOrWhiteSpace(req.TrackingNo)) return (null, false, "运单号不能为空");
        if (string.IsNullOrWhiteSpace(req.Status)) return (null, false, "轨迹状态不能为空");

        var existing = await db.TrackingEvents.FirstOrDefaultAsync(
            x => x.WmsLabelId == req.LabelId && x.Status == req.Status && x.EventAt == req.EventAt);
        if (existing != null) return (existing, false, null);

        var order = await db.Orders.Include(x => x.Shop).ThenInclude(s => s!.Channel)
            .FirstOrDefaultAsync(x => x.TrackingNo == req.TrackingNo);
        var evt = new OmsTrackingEvent
        {
            WmsLabelId = req.LabelId,
            TrackingNo = req.TrackingNo,
            Carrier = req.Carrier,
            DestinationCountry = req.DestinationCountry,
            Status = req.Status,
            ExceptionType = req.ExceptionType,
            EventAt = req.EventAt,
            MatchStatus = order is null ? "unmatched" : "matched",
            PlatformPushStatus = "skipped",
            OrderId = order?.OrderId,
            CreatedAt = DateTime.UtcNow,
        };

        if (order is not null)
        {
            order.TrackingStatus = req.Status;
            order.UpdatedAt = DateTime.UtcNow;
            try
            {
                var channelCode = order.Shop?.Channel?.ChannelCode;
                if (!string.IsNullOrWhiteSpace(channelCode))
                {
                    var push = await factory.GetAdapter(channelCode).PushTrackingAsync(
                        new ChannelTrackingInfo(order.ExternalOrderNo, req.TrackingNo,
                            req.Status, req.ExceptionType, req.EventAt));
                    evt.PlatformPushStatus = push.Success ? "sent" : "failed";
                    if (!push.Success) logger.LogWarning("[tracking] platform push failed: {Message}", push.Message);
                }
            }
            catch (Exception ex)
            {
                evt.PlatformPushStatus = "failed";
                logger.LogWarning(ex, "[tracking] platform push error: order={OrderNo}", order.ExternalOrderNo);
            }
        }

        db.TrackingEvents.Add(evt);
        await db.SaveChangesAsync();
        return (evt, true, null);
    }

    public async Task<object> GetEventsAsync(string? trackingNo)
    {
        var q = db.TrackingEvents.AsQueryable();
        if (!string.IsNullOrWhiteSpace(trackingNo)) q = q.Where(x => x.TrackingNo == trackingNo);
        return await q.OrderByDescending(x => x.EventId).ToListAsync();
    }
}
