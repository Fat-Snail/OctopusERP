using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>CB-22 轨迹事件输入；exception 状态必须带 ExceptionType。</summary>
public record TrackingEventInput(
    string Status,
    string? ExceptionType = null,
    string? Location = null,
    string? Description = null,
    DateTime? EventAt = null);

/// <summary>
/// CB-22 物流轨迹：事件采集 → 面单状态推进 → OMS 回传；异常件自动开告警单。
/// 面单状态仍沿用 CB-21 的 in_transit / delivered / exception 三态，事件保留完整时间线。
/// </summary>
public class TrackingService(WmsDbContext db, WebhookSender webhook)
{
    public static readonly string[] AllowedStatuses =
        ["picked_up", "in_transit", "customs_clearance", "out_for_delivery", "delivered", "exception"];

    public static readonly string[] ExceptionTypes = ["delay", "lost", "refused", "damage", "customs_hold"];

    public async Task<List<WmsTrackingEvent>> GetEventsAsync(long labelId)
        => await db.TrackingEvents.Where(x => x.LabelId == labelId)
            .OrderBy(x => x.EventAt).ThenBy(x => x.EventId).ToListAsync();

    public async Task<object> GetAlertsAsync(string? status)
    {
        var q = db.TrackingAlerts.AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.AlertId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    /// <summary>采集一条轨迹事件；幂等非必需（物流回执本身按事件追加），但终态后禁止继续写入。</summary>
    public async Task<(WmsTrackingEvent? Event, string? Error)> AppendAsync(long labelId, TrackingEventInput input)
    {
        var label = await db.ShippingLabels.FindAsync(labelId);
        if (label is null) return (null, "面单不存在");
        if (label.Status is "delivered" or "exception") return (null, $"面单已处于终态 {label.Status}，不可继续追加轨迹");

        var status = input.Status?.Trim().ToLowerInvariant() ?? "";
        if (!AllowedStatuses.Contains(status)) return (null, $"非法轨迹状态：{input.Status}");

        string? exceptionType = null;
        if (status == "exception")
        {
            exceptionType = input.ExceptionType?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(exceptionType) || !ExceptionTypes.Contains(exceptionType))
                return (null, $"异常件必须指定异常类型（{string.Join("/", ExceptionTypes)}）");
        }

        var now = DateTime.UtcNow;
        var evt = new WmsTrackingEvent
        {
            LabelId = labelId,
            TrackingNo = label.TrackingNo,
            Status = status,
            ExceptionType = exceptionType,
            Location = input.Location,
            Description = input.Description,
            RawJson = "{}",
            EventAt = input.EventAt ?? now,
            CreatedAt = now,
        };
        db.TrackingEvents.Add(evt);

        if (status == "exception")
        {
            db.TrackingAlerts.Add(new WmsTrackingAlert
            {
                LabelId = labelId,
                TrackingNo = label.TrackingNo,
                AlertType = exceptionType!,
                Severity = exceptionType is "lost" or "refused" ? "critical" : "warning",
                Message = input.Description ?? $"运单 {label.TrackingNo} 发生异常：{exceptionType}",
                Status = "open",
                CreatedAt = now,
            });
            label.Status = "exception";
        }
        else
        {
            if (status == "delivered")
            {
                label.Status = "delivered";
                label.DeliveredAt = evt.EventAt;
            }
            else
            {
                label.Status = "in_transit";
            }
        }

        await db.SaveChangesAsync();

        webhook.PostToOms("/api/webhook/wms/tracking", new
        {
            labelId,
            trackingNo = label.TrackingNo,
            carrier = label.Carrier,
            destinationCountry = label.DestinationCountry,
            status,
            exceptionType,
            eventAt = evt.EventAt,
        });
        return (evt, null);
    }

    /// <summary>异常告警闭环：登记处理结果并关闭。</summary>
    public async Task<(WmsTrackingAlert? Alert, string? Error)> CloseAlertAsync(long alertId, string? note)
    {
        var alert = await db.TrackingAlerts.FindAsync(alertId);
        if (alert is null) return (null, "告警不存在");
        if (alert.Status == "closed") return (null, "告警已关闭");
        alert.Status = "closed";
        alert.ClosedAt = DateTime.UtcNow;
        alert.CloseNote = note;
        await db.SaveChangesAsync();
        return (alert, null);
    }
}
