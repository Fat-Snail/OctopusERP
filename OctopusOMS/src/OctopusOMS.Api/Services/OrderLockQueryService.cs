using Microsoft.EntityFrameworkCore;
using OctopusCommon.Services;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>锁库台账查询与报表汇总：受服务端订单数据范围约束，释放时间快照与口径统一由服务端计算。</summary>
public class OrderLockQueryService(OmsDbContext db, UmcUserService? umc = null)
{
    public async Task<(List<OmsOrderLockRowDto> rows, int total)> QueryAsync(
        IReadOnlyList<long>? scopeCreatedBy, string? orderNo = null, string? skuCode = null,
        string? warehouseCode = null, string? status = null, long? orderId = null,
        int? expiringWithinMinutes = null, int pageNum = 1, int pageSize = 20)
    {
        var now = DateTime.UtcNow;
        var raw = await (from l in db.OrderLocks
                         join o in db.Orders on l.OrderId equals o.OrderId
                         join it in db.OrderItems on l.OrderItemId equals it.ItemId into gj
                         from it in gj.DefaultIfEmpty()
                         select new { l, o, ProductName = it != null ? it.ProductName : "" }).ToListAsync();

        var q = raw.AsEnumerable();
        if (scopeCreatedBy is not null)
            q = scopeCreatedBy.Count == 0 ? [] : q.Where(x => scopeCreatedBy.Contains(x.o.CreatedBy));
        if (orderId.HasValue) q = q.Where(x => x.l.OrderId == orderId.Value);
        if (!string.IsNullOrWhiteSpace(orderNo))
        {
            var k = orderNo.Trim();
            q = q.Where(x => x.l.OrderNo.Contains(k, StringComparison.OrdinalIgnoreCase)
                || (x.o.ExternalOrderNo != null && x.o.ExternalOrderNo.Contains(k, StringComparison.OrdinalIgnoreCase)));
        }
        if (!string.IsNullOrWhiteSpace(skuCode))
            q = q.Where(x => x.l.ChannelSkuCode.Contains(skuCode.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(warehouseCode))
            q = q.Where(x => x.l.WarehouseCode == warehouseCode.Trim());
        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(x => x.l.Status == status.Trim());
        if (expiringWithinMinutes.HasValue && expiringWithinMinutes.Value > 0)
        {
            var limit = now.AddMinutes(expiringWithinMinutes.Value);
            q = q.Where(x => x.l.Status == "held" && x.l.ExpiresAt != null && x.l.ExpiresAt <= limit);
        }

        var list = q.OrderByDescending(x => x.l.LockedAt).ThenByDescending(x => x.l.LockId).ToList();
        var total = list.Count;
        var lineGroups = await db.OrderLineages.ToListAsync();
        var groupByOp = lineGroups.Where(g => !string.IsNullOrWhiteSpace(g.OperationId))
            .GroupBy(g => g.OperationId).ToDictionary(g => g.Key, g => g.First().GroupNo);

        var page = list.Skip((Math.Max(1, pageNum) - 1) * Math.Clamp(pageSize, 1, 200))
            .Take(Math.Clamp(pageSize, 1, 200)).ToList();
        var users = umc is null
            ? new Dictionary<long, UmcUserSnapshot>()
            : (await umc.GetBatchAsync(page.Select(x => x.o.CreatedBy))).ToDictionary(u => u.UserId);
        var rows = page.Select(x =>
        {
            users.TryGetValue(x.o.CreatedBy, out var u);
            return new OmsOrderLockRowDto(
                x.l.LockId, x.l.OrderId, x.l.OrderNo, x.l.OrderItemId,
                x.o.CustomerName, x.o.Status, x.l.ChannelSkuCode, x.ProductName,
                x.l.WarehouseCode, x.l.Quantity, x.l.Status, x.l.LockedAt, x.l.ExpiresAt, x.l.ClosedAt,
                x.l.Status == "held" && x.l.ExpiresAt.HasValue
                    ? (int)Math.Round((x.l.ExpiresAt.Value - now).TotalSeconds) : (int?)null,
                x.l.Status == "held" && x.l.ExpiresAt.HasValue && x.l.ExpiresAt.Value < now
                    ? (int)Math.Round((now - x.l.ExpiresAt.Value).TotalSeconds) : (int?)null,
                x.l.ReleaseReason, x.l.SourceOperationId,
                x.l.SourceOperationId != null && groupByOp.TryGetValue(x.l.SourceOperationId, out var gno) ? gno : null,
                x.l.OperatorName, x.l.AllocationRuleId, x.o.CreatedBy,
                u is null ? string.Empty : (string.IsNullOrWhiteSpace(u.NickName) ? u.UserName : u.NickName),
                u?.CompanyName ?? string.Empty,
                u?.DeptName ?? string.Empty);
        }).ToList();
        return (rows, total);
    }

    public async Task<List<OmsOrderLockEvent>> GetEventsAsync(long? lockId, long? orderId)
    {
        var q = db.OrderLockEvents.AsQueryable();
        if (lockId.HasValue) q = q.Where(e => e.LockId == lockId.Value);
        if (orderId.HasValue) q = q.Where(e => e.OrderId == orderId.Value);
        return await q.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.EventId).Take(200).ToListAsync();
    }

    public async Task<OmsLockSummaryDto> GetSummaryAsync(IReadOnlyList<long>? scopeCreatedBy)
    {
        var now = DateTime.UtcNow;
        var raw = await (from l in db.OrderLocks
                         join o in db.Orders on l.OrderId equals o.OrderId
                         select new { l, o }).ToListAsync();
        if (scopeCreatedBy is not null)
            raw = scopeCreatedBy.Count == 0 ? [] : raw.Where(x => scopeCreatedBy.Contains(x.o.CreatedBy)).ToList();

        var held = raw.Where(x => x.l.Status == "held").Select(x => x.l).ToList();
        var soon = now.AddMinutes(30);
        var expiring = held.Where(l => l.ExpiresAt.HasValue && l.ExpiresAt <= soon).ToList();
        var overdue = held.Where(l => l.ExpiresAt.HasValue && l.ExpiresAt < now).ToList();
        var cancelledHeld = raw.Where(x => x.l.Status == "held"
            && (x.o.Status == "cancelled" || x.o.Status == "refunded")).Select(x => x.l).ToList();

        return new OmsLockSummaryDto(
            HeldCount: held.Count,
            HeldQty: held.Sum(l => l.Quantity),
            HeldSkuCount: held.Select(l => l.ChannelSkuCode).Distinct().Count(),
            ExpiringSoonCount: expiring.Count,
            ExpiringSoonQty: expiring.Sum(l => l.Quantity),
            OverdueCount: overdue.Count,
            OverdueQty: overdue.Sum(l => l.Quantity),
            CancelledHeldCount: cancelledHeld.Count,
            CancelledHeldQty: cancelledHeld.Sum(l => l.Quantity),
            ConsumedQty: raw.Where(x => x.l.Status == "consumed").Sum(x => x.l.Quantity),
            ReleasedQty: raw.Where(x => x.l.Status == "released").Sum(x => x.l.Quantity),
            ByReason: raw.Where(x => !string.IsNullOrEmpty(x.l.ReleaseReason))
                .GroupBy(x => x.l.ReleaseReason!).ToDictionary(g => g.Key, g => g.Sum(x => x.l.Quantity)),
            TopSkus: held.GroupBy(l => l.ChannelSkuCode)
                .Select(g => new OmsLockSkuRow(g.Key, g.Sum(l => l.Quantity), g.Select(l => l.WarehouseCode).Distinct().Count()))
                .OrderByDescending(x => x.Quantity).Take(10).ToList());
    }
}

public sealed record OmsOrderLockRowDto(
    long LockId, long OrderId, string OrderNo, long OrderItemId,
    string CustomerName, string OrderStatus, string ChannelSkuCode, string ProductName,
    string WarehouseCode, int Quantity, string Status, DateTime LockedAt, DateTime? ExpiresAt, DateTime? ClosedAt,
    int? RemainingSeconds, int? OverdueSeconds, string? ReleaseReason, string? SourceOperationId, string? GroupNo,
    string? OperatorName, long? AllocationRuleId, long CreatedBy,
    string SalesName, string OwnerCompany, string OwnerDept);

public sealed record OmsLockSkuRow(string SkuCode, int Quantity, int WarehouseCount);

public sealed record OmsLockSummaryDto(
    int HeldCount, int HeldQty, int HeldSkuCount,
    int ExpiringSoonCount, int ExpiringSoonQty,
    int OverdueCount, int OverdueQty,
    int CancelledHeldCount, int CancelledHeldQty,
    int ConsumedQty, int ReleasedQty,
    Dictionary<string, int> ByReason, List<OmsLockSkuRow> TopSkus);
