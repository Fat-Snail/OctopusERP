using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>
/// 订单模拟锁库凭证服务：负责把 FR-05 分配决策落为可追溯的逐明细凭证，
/// 并提供统一的持有/释放/兑现/转移与事件追加能力。
/// 口径：AvailableQty 为物理账面，LockedQty 为已锁定；可售 = AvailableQty - LockedQty - InTransitQty。
/// </summary>
public class OrderLockService(OmsDbContext db, IConfiguration config)
{
    public static TimeSpan GetTtl(IConfiguration config) =>
        TimeSpan.FromMinutes(Math.Clamp(config.GetValue("Inventory:LockTtlMinutes", 30), 1, 1440));

    /// <summary>
    /// 依据分配决策为订单生成 held 凭证与 lock 事件（不单独 SaveChanges，由调用方在同一事务提交）。
    /// 未命中任何分配（无规则 / 预售 / 库存不足转预售）时不生成凭证。
    /// </summary>
    public List<OmsOrderLock> PlanLocks(OmsOrder order, InventoryDecision decision, DateTime? now = null,
        IReadOnlyCollection<long>? eligibleItemIds = null)
    {
        var result = new List<OmsOrderLock>();
        if (decision.Allocations.Count == 0) return result;

        var ts = now ?? DateTime.UtcNow;
        var expiresAt = PendingPaymentStatuses.Contains(order.Status) ? ts.Add(GetTtl(config)) : (DateTime?)null;
        var remaining = order.Items
            .Where(i => !i.IsGift && (eligibleItemIds == null || eligibleItemIds.Contains(i.ItemId)))
            .Select(i => (item: i, left: (int)Math.Ceiling(i.Quantity))).ToList();

        foreach (var alloc in decision.Allocations)
        {
            foreach (var wh in alloc.Allocations)
            {
                var need = wh.Quantity;
                while (need > 0)
                {
                    var idx = remaining.FindIndex(x => x.left > 0 &&
                        x.item.ChannelSkuCode.Equals(alloc.ChannelSkuCode, StringComparison.OrdinalIgnoreCase));
                    if (idx < 0) break;
                    var slot = remaining[idx];
                    var take = Math.Min(need, slot.left);
                    var lockRow = new OmsOrderLock
                    {
                        OrderId = order.OrderId,
                        OrderItemId = slot.item.ItemId,
                        OrderNo = order.OrderNo,
                        ChannelSkuCode = alloc.ChannelSkuCode,
                        WarehouseCode = wh.WarehouseCode,
                        Quantity = take,
                        Status = "held",
                        LockedAt = ts,
                        ExpiresAt = expiresAt,
                        AllocationRuleId = decision.RuleId,
                    };
                    db.OrderLocks.Add(lockRow);
                    result.Add(lockRow);
                    remaining[idx] = (slot.item, slot.left - take);
                    need -= take;
                }
            }
        }

        // SaveChanges 后回填 LockId 再补事件，避免 EF 临时主键污染流水
        return result;
    }

    public static readonly HashSet<string> PendingPaymentStatuses =
        new(StringComparer.OrdinalIgnoreCase) { "created", "risk_hold", "presale" };

    /// <summary>追加写一条锁库事件（调用方统一提交）。</summary>
    public void WriteEvent(OmsOrderLock row, string action, string? fromStatus, string toStatus,
        string? reason, string? operatorName, string? sourceOperationId, object? snapshot = null)
    {
        db.OrderLockEvents.Add(new OmsOrderLockEvent
        {
            LockId = row.LockId,
            OrderId = row.OrderId,
            OrderNo = row.OrderNo,
            Action = action,
            FromStatus = fromStatus,
            ToStatus = toStatus,
            ChannelSkuCode = row.ChannelSkuCode,
            WarehouseCode = row.WarehouseCode,
            Quantity = row.Quantity,
            Reason = reason,
            SourceOperationId = sourceOperationId,
            OperatorName = operatorName,
            SnapshotJson = snapshot is null ? null : JsonSerializer.Serialize(snapshot),
            CreatedAt = DateTime.UtcNow,
        });
    }

    /// <summary>当前未关闭（held）的凭证总量，按 SKU × 仓汇总，供守恒断言使用。</summary>
    public async Task<Dictionary<(string sku, string wh), int>> HeldQuantitiesAsync(IReadOnlyList<long> orderIds)
    {
        var rows = await db.OrderLocks
            .Where(l => orderIds.Contains(l.OrderId) && l.Status == "held")
            .ToListAsync();
        return rows.GroupBy(l => (l.ChannelSkuCode, l.WarehouseCode))
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
    }

    /// <summary>
    /// 统一释放入口：released 只减 LockedQty；wms_consumed 兑现时同时扣 AvailableQty 与 LockedQty。
    /// 幂等：只处理 status=held 的凭证。返回 (处理数量, 错误信息)。
    /// </summary>
    public async Task<(int count, string? error)> ReleaseAsync(long orderId, string reason,
        string? operatorName = null, bool cancelOrder = false, string? action = null, bool force = false)
    {
        var order = await db.Orders.FindAsync(orderId);
        if (order == null) return (0, "订单不存在");
        if (!force && reason != "wms_consumed" && order.Status is "shipped" or "completed" or "processing")
            return (0, $"订单状态 {order.Status} 不允许释放锁库");
        if (reason == "payment_timeout" && !PendingPaymentStatuses.Contains(order.Status))
            return (0, "订单已付款，不执行超时释放");

        var held = await db.OrderLocks.Where(l => l.OrderId == orderId && l.Status == "held").ToListAsync();
        if (held.Count == 0) return (0, null);

        var now = DateTime.UtcNow;
        var isConsume = reason == "wms_consumed";
        var act = action ?? (isConsume ? "consume" : reason == "payment_timeout" ? "expire" : "release");
        var toStatus = isConsume ? "consumed" : "released";
        var stocks = await db.InventoryStocks.ToListAsync();

        foreach (var l in held)
        {
            var stock = stocks.FirstOrDefault(s => s.ChannelSkuCode == l.ChannelSkuCode && s.WarehouseCode == l.WarehouseCode);
            if (stock != null)
            {
                stock.LockedQty = Math.Max(0, stock.LockedQty - l.Quantity);
                if (isConsume) stock.AvailableQty = Math.Max(0, stock.AvailableQty - l.Quantity);
                stock.UpdatedAt = now;
            }
            var from = l.Status;
            l.Status = toStatus;
            l.ClosedAt = now;
            l.ReleaseReason = reason;
            l.OperatorName = operatorName;
            WriteEvent(l, act, from, toStatus, reason, operatorName, l.SourceOperationId,
                new { orderStatus = order.Status, lockedQtyAfter = stock?.LockedQty });
        }
        if (cancelOrder)
        {
            order.Status = "cancelled";
            order.Remark = string.IsNullOrWhiteSpace(order.Remark)
                ? "未付款超时自动取消并释放锁库"
                : order.Remark + " | 未付款超时自动取消并释放锁库";
            order.UpdatedAt = now;
        }
        await db.SaveChangesAsync();
        return (held.Count, null);
    }

    /// <summary>支付成功后清除倒计时，凭证进入履约持有。</summary>
    public async Task<int> ClearExpiryAsync(long orderId, string? operatorName = null)
    {
        var held = await db.OrderLocks.Where(l => l.OrderId == orderId && l.Status == "held").ToListAsync();
        var touched = false;
        foreach (var l in held.Where(l => l.ExpiresAt.HasValue))
        {
            var old = l.ExpiresAt;
            l.ExpiresAt = null;
            touched = true;
            WriteEvent(l, "renew", "held", "held", "订单已支付，转履约持有", operatorName, l.SourceOperationId,
                new { previousExpiresAt = old });
        }
        if (touched) await db.SaveChangesAsync();
        return held.Count;
    }

    /// <summary>手动延长或取消到期倒计时（expiresInMinutes 为 null 表示取消倒计时）。</summary>
    public async Task<(bool ok, string? error)> RenewAsync(long lockId, int? expiresInMinutes, string? operatorName)
    {
        var row = await db.OrderLocks.FindAsync(lockId);
        if (row == null || row.Status != "held") return (false, "锁库凭证不存在或已关闭");
        var old = row.ExpiresAt;
        row.ExpiresAt = expiresInMinutes.HasValue
            ? DateTime.UtcNow.AddMinutes(Math.Clamp(expiresInMinutes.Value, 1, 1440))
            : null;
        WriteEvent(row, "renew", "held", "held", "人工调整到期时间", operatorName, row.SourceOperationId,
            new { previousExpiresAt = old, newExpiresAt = row.ExpiresAt });
        await db.SaveChangesAsync();
        return (true, null);
    }

    /// <summary>扫描未付款到期凭证，事务内自动取消订单并释放。</summary>
    public async Task<int> ExpireOverdueAsync()
    {
        var now = DateTime.UtcNow;
        var dueIds = await db.OrderLocks
            .Where(l => l.Status == "held" && l.ExpiresAt != null && l.ExpiresAt <= now)
            .Select(l => l.OrderId).Distinct().ToListAsync();
        var released = 0;
        foreach (var id in dueIds)
        {
            var (count, _) = await ReleaseAsync(id, "payment_timeout", "system", cancelOrder: true);
            released += count;
        }
        return released;
    }

    /// <summary>对账修复：作废/退款单残留 held 释放，已发货/完工单残留 held 兑现。</summary>
    public async Task<int> ReconcileAsync(string? operatorName = null)
    {
        var bad = await (from l in db.OrderLocks
                         join o in db.Orders on l.OrderId equals o.OrderId
                         where l.Status == "held" && (o.Status == "cancelled" || o.Status == "refunded"
                             || o.Status == "shipped" || o.Status == "completed")
                         select new { l.OrderId, o.Status }).Distinct().ToListAsync();
        var fixedCount = 0;
        foreach (var row in bad)
        {
            var released = row.Status is "cancelled" or "refunded";
            var (count, _) = await ReleaseAsync(row.OrderId, released ? "reconcile_cancelled" : "reconcile_consumed",
                operatorName, force: true, action: released ? "reconcile" : "consume");
            fixedCount += count;
        }
        return fixedCount;
    }
}
