using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Services;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>
/// 订单层人工拆合单：只重组明细归属，不改变 SKU 总量，因此不触碰 FR-05 已锁定的库存。
/// 所有操作在单事务内完成，先做边界与守恒断言，再追加写血缘审计；clientRequestId 保证幂等。
/// </summary>
public class OrderSplitMergeService(OmsDbContext db, UmcUserService umc, IConfiguration config,
    OrderLockService orderLocks)
{
    public async Task<(List<OmsOrder>? orders, string? error)> MergeAsync(MergeOrderInput input, long operatorId)
    {
        var requestId = string.IsNullOrWhiteSpace(input.ClientRequestId)
            ? $"MERGE-REQ-{Guid.NewGuid():N}" : input.ClientRequestId.Trim();
        var cached = await FindByOperationIdAsync(requestId);
        if (cached != null) return (cached, null);

        var ids = (input.OrderIds ?? []).Distinct().ToList();
        var orders = await db.Orders.Include(x => x.Items)
            .Where(x => ids.Contains(x.OrderId)).OrderBy(x => x.OrderDate).ThenBy(x => x.OrderId).ToListAsync();
        if (orders.Count != ids.Count) return (null, "部分订单不存在");

        var err = OrderSplitMergeValidator.ValidateMerge(orders);
        if (err != null) return (null, err);

        var target = orders[0];
        // 合并过程会就地修改 target.Items 的数量/金额，先做值拷贝快照再用于守恒断言
        var beforeItems = orders.SelectMany(o => o.Items).Select(CopyLine).ToList();
        var beforeTotal = orders.Sum(o => o.TotalAmount);
        var beforePaid = orders.Sum(o => o.PaidAmount);
        var groupNo = $"MERGE-{Guid.NewGuid().ToString("N")[..12].ToUpper()}";
        var now = DateTime.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync();
        // 二次幂等检查：并发重复请求在事务内只能落地一条血缘
        if (await db.OrderLineages.AnyAsync(l => l.OperationId == requestId))
        {
            await tx.RollbackAsync();
            return (await FindByOperationIdAsync(requestId), null);
        }

        foreach (var source in orders.Skip(1))
        {
            foreach (var it in source.Items)
                MergeLineInto(target, it);
            source.Status = "cancelled";
            source.OrderType = "merged";
            source.ParentOrderId = target.OrderId;
            source.SplitGroup = groupNo;
            source.Remark = AppendRemark(source.Remark, $"合单至:{target.OrderNo} | 操作:{groupNo}");
            source.UpdatedAt = now;
        }

        target.TotalAmount = OrderSplitMergeValidator.NonGiftTotal(target.Items);
        target.PaidAmount = beforePaid;
        target.OrderType = "merged";
        target.SplitGroup = groupNo;
        target.Remark = AppendRemark(target.Remark,
            $"合并来源:{string.Join(",", orders.Skip(1).Select(o => o.OrderNo))} | 操作:{groupNo}");
        target.UpdatedAt = now;

        var conservationErr = OrderSplitMergeValidator.AssertConservation(
            beforeItems, target.Items, beforeTotal, target.TotalAmount, beforePaid, target.PaidAmount);
        if (conservationErr != null)
        {
            await tx.RollbackAsync();
            return (null, conservationErr);
        }

        await db.SaveChangesAsync();
        var operatorName = await ResolveOperatorNameAsync(operatorId);
        var lockSummary = await TransferLocksAsync(orders, [target], groupNo, "merge", operatorName, now);
        if (lockSummary.Error != null)
        {
            await tx.RollbackAsync();
            return (null, lockSummary.Error);
        }
        db.OrderLineages.Add(new OmsOrderLineage
        {
            OperationId = requestId,
            Action = "merge",
            GroupNo = groupNo,
            SourceOrderIds = JsonSerializer.Serialize(orders.Select(o => o.OrderId).ToList()),
            ResultOrderIds = JsonSerializer.Serialize(new List<long> { target.OrderId }),
            Reason = input.Reason,
            OperatorId = operatorId,
            OperatorName = operatorName,
            SnapshotJson = JsonSerializer.Serialize(new
            {
                beforeTotal, afterTotal = target.TotalAmount,
                beforePaid, afterPaid = target.PaidAmount,
                skuQuantities = OrderSplitMergeValidator.SkuQuantities(target.Items),
                locks = lockSummary.Snapshot,
                sources = orders.Select(o => new { o.OrderId, o.OrderNo, o.TotalAmount, o.PaidAmount, o.Status }),
            }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return (new List<OmsOrder> { target }, null);
    }

    public async Task<(List<OmsOrder>? orders, string? error)> SplitAsync(long orderId, SplitOrderInput input, long operatorId)
    {
        var requestId = string.IsNullOrWhiteSpace(input.ClientRequestId)
            ? $"SPLIT-REQ-{Guid.NewGuid():N}" : input.ClientRequestId.Trim();
        var cached = await FindByOperationIdAsync(requestId);
        if (cached != null) return (cached, null);

        var order = await db.Orders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OrderId == orderId);
        if (order == null) return (null, "订单不存在");
        var groups = (input.Groups ?? [])
            .Select(g => (g?.ItemIds ?? []).Distinct().ToList()).ToList();

        var err = OrderSplitMergeValidator.ValidateSplit(order, groups);
        if (err != null) return (null, err);

        var beforeItems = order.Items.ToList();
        var beforeTotal = order.TotalAmount;
        var beforePaid = order.PaidAmount;
        var groupNo = $"SPLIT-{Guid.NewGuid().ToString("N")[..12].ToUpper()}";
        var now = DateTime.UtcNow;

        var groupItems = groups.Select(g => order.Items.Where(i => g.Contains(i.ItemId)).ToList()).ToList();
        var groupTotals = groupItems.Select(OrderSplitMergeValidator.NonGiftTotal).ToList();
        var paidParts = OrderSplitMergeValidator.AllocatePaidAmount(beforePaid, groupTotals);

        await using var tx = await db.Database.BeginTransactionAsync();
        if (await db.OrderLineages.AnyAsync(l => l.OperationId == requestId))
        {
            await tx.RollbackAsync();
            return (await FindByOperationIdAsync(requestId), null);
        }

        var children = new List<OmsOrder>();
        for (var i = 0; i < groupItems.Count; i++)
        {
            var child = new OmsOrder
            {
                OrderNo = $"OMS-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}",
                ShopId = order.ShopId,
                ChannelId = order.ChannelId,
                ExternalOrderNo = await NextExternalNoAsync(order, i + 1),
                CustomerName = order.CustomerName,
                CustomerPhone = order.CustomerPhone,
                ShipAddress = order.ShipAddress,
                Currency = order.Currency,
                Status = order.Status,
                OrderDate = order.OrderDate,
                FulfillmentDueAt = order.FulfillmentDueAt,
                PaidAt = order.PaidAt,
                CrmContractId = order.CrmContractId,
                ParentOrderId = order.OrderId,
                OrderType = "split",
                SplitGroup = groupNo,
                WarehouseCode = order.WarehouseCode,
                AllocationRuleId = order.AllocationRuleId,
                DestinationCountry = order.DestinationCountry,
                CurrencyCode = order.CurrencyCode,
                PlatformOrderNo = order.PlatformOrderNo,
                CreatedBy = order.CreatedBy,
                TotalAmount = groupTotals[i],
                PaidAmount = paidParts[i],
                Remark = AppendRemark(order.Remark, $"来源单号:{order.OrderNo} | 操作:{groupNo}"),
                CreatedAt = now,
                UpdatedAt = now,
            };
            foreach (var sourceItem in groupItems[i])
                child.Items.Add(CopyLine(sourceItem));
            db.Orders.Add(child);
            children.Add(child);
        }

        order.Status = "cancelled";
        order.OrderType = "split";
        order.SplitGroup = groupNo;
        order.Remark = AppendRemark(order.Remark,
            $"拆单生成:{string.Join(",", children.Select(c => c.OrderNo))} | 操作:{groupNo}");
        order.UpdatedAt = now;

        var afterItems = children.SelectMany(c => c.Items).ToList();
        var conservationErr = OrderSplitMergeValidator.AssertConservation(
            beforeItems, afterItems, beforeTotal, children.Sum(c => c.TotalAmount), beforePaid, children.Sum(c => c.PaidAmount));
        if (conservationErr != null)
        {
            await tx.RollbackAsync();
            return (null, conservationErr);
        }

        // 先落库生成子单 OrderId，再写血缘中的 ResultOrderIds / SnapshotJson
        await db.SaveChangesAsync();
        var operatorName = await ResolveOperatorNameAsync(operatorId);
        var lockSummary = await TransferLocksAsync([order], children, groupNo, "split", operatorName, now);
        if (lockSummary.Error != null)
        {
            await tx.RollbackAsync();
            return (null, lockSummary.Error);
        }
        db.OrderLineages.Add(new OmsOrderLineage
        {
            OperationId = requestId,
            Action = "split",
            GroupNo = groupNo,
            SourceOrderIds = JsonSerializer.Serialize(new List<long> { order.OrderId }),
            ResultOrderIds = JsonSerializer.Serialize(children.Select(c => c.OrderId).ToList()),
            Reason = input.Reason,
            OperatorId = operatorId,
            OperatorName = operatorName,
            SnapshotJson = JsonSerializer.Serialize(new
            {
                beforeTotal, afterTotal = children.Sum(c => c.TotalAmount),
                beforePaid, afterPaid = children.Sum(c => c.PaidAmount),
                skuQuantities = OrderSplitMergeValidator.SkuQuantities(afterItems),
                paidAllocation = paidParts,
                locks = lockSummary.Snapshot,
                results = children.Select(c => new { c.OrderId, c.OrderNo, c.TotalAmount, c.PaidAmount }),
            }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return (children, null);
    }

    /// <summary>血缘链路：命中任意源单或结果单的操作，按时间倒序。</summary>
    public async Task<List<OrderLineageDto>> GetLineageAsync(long orderId)
    {
        // ID 列表以 JSON 数字数组存储，按值精确匹配避免字符串包含误判（如 1 命中 12）
        var candidates = await db.OrderLineages
            .OrderByDescending(l => l.CreatedAt).ThenByDescending(l => l.LineageId)
            .Take(200).ToListAsync();
        var list = candidates.Where(l =>
            ParseIds(l.SourceOrderIds).Contains(orderId) || ParseIds(l.ResultOrderIds).Contains(orderId))
            .Take(50).ToList();
        var allIds = list.SelectMany(l => ParseIds(l.SourceOrderIds).Concat(ParseIds(l.ResultOrderIds))).Distinct().ToList();
        var nos = await db.Orders.Where(o => allIds.Contains(o.OrderId))
            .ToDictionaryAsync(o => o.OrderId, o => o.OrderNo);
        return list.Select(l => new OrderLineageDto(
            l.LineageId, l.OperationId, l.Action, l.GroupNo,
            ParseIds(l.SourceOrderIds), ParseIds(l.ResultOrderIds),
            ParseIds(l.SourceOrderIds).Select(id => nos.TryGetValue(id, out var n) ? n : $"#{id}").ToList(),
            ParseIds(l.ResultOrderIds).Select(id => nos.TryGetValue(id, out var n) ? n : $"#{id}").ToList(),
            l.Reason, l.OperatorId, l.OperatorName, l.SnapshotJson, l.CreatedAt)).ToList();
    }

    /// <summary>合单候选：同店铺、同买家、同地址、同仓、同币种、同状态且未下推 WMS。</summary>
    public async Task<List<OmsOrder>> GetMergeCandidatesAsync(long orderId)
    {
        var order = await db.Orders.FindAsync(orderId);
        if (order == null) return [];
        return await db.Orders.Include(x => x.Items)
            .Where(x => x.OrderId != orderId
                && x.ShopId == order.ShopId
                && x.CustomerName == order.CustomerName
                && x.ShipAddress == order.ShipAddress
                && x.WarehouseCode == order.WarehouseCode
                && x.Currency == order.Currency
                && x.Status == order.Status
                && x.WmsOutboundOrderId == null
                && OrderSplitMergeValidator.AllowedStatuses.Contains(x.Status))
            .OrderByDescending(x => x.OrderDate).Take(50).ToListAsync();
    }

    private async Task<List<OmsOrder>?> FindByOperationIdAsync(string requestId)
    {
        var lineage = await db.OrderLineages.FirstOrDefaultAsync(l => l.OperationId == requestId);
        if (lineage == null) return null;
        var ids = ParseIds(lineage.ResultOrderIds);
        return await db.Orders.Include(x => x.Items).Where(x => ids.Contains(x.OrderId)).ToListAsync();
    }

    private async Task<string> NextExternalNoAsync(OmsOrder order, int index)
    {
        var baseNo = string.IsNullOrWhiteSpace(order.ExternalOrderNo) ? order.OrderNo : order.ExternalOrderNo;
        var candidate = $"{baseNo}-{index}";
        if (await db.Orders.AnyAsync(x => x.ShopId == order.ShopId && x.ExternalOrderNo == candidate))
            candidate = $"{baseNo}-{index}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}";
        return candidate;
    }

    /// <summary>
    /// 拆合单锁库凭证转移：源单 held 凭证按 SKU×仓守恒转入结果单，
    /// 追加写 transfer/lock 事件并串联 groupNo 与 ParentLockId，全程可回放。
    /// </summary>
    private async Task<LockTransferResult> TransferLocksAsync(
        IReadOnlyList<OmsOrder> sourceOrders, IReadOnlyList<OmsOrder> targetOrders,
        string groupNo, string action, string? operatorName, DateTime now)
    {
        var sourceIds = sourceOrders.Select(o => o.OrderId).ToList();
        var held = await db.OrderLocks.Where(l => sourceIds.Contains(l.OrderId) && l.Status == "held").ToListAsync();
        if (held.Count == 0) return new(null, new { movedLocks = 0, movedQty = 0, note = "源单无锁库凭证" });

        var buckets = held.Select(l => new LockBucket(l)).ToList();
        var before = buckets.GroupBy(b => (b.Sku, b.Wh))
            .ToDictionary(g => g.Key, g => g.Sum(b => b.Qty));

        var created = new List<OmsOrderLock>();
        foreach (var target in targetOrders)
        {
            var pending = OrderLockService.PendingPaymentStatuses.Contains(target.Status)
                ? buckets.Select(b => b.ExpiresAt).Where(x => x.HasValue)
                    .Select(x => x!.Value).DefaultIfEmpty(now.Add(OrderLockService.GetTtl(config))).Min()
                : (DateTime?)null;
            foreach (var item in target.Items.Where(i => !i.IsGift))
            {
                var need = (int)Math.Ceiling(item.Quantity);
                foreach (var bucket in buckets.Where(b => b.Sku == item.ChannelSkuCode && b.Qty > 0))
                {
                    if (need <= 0) break;
                    var take = Math.Min(need, bucket.Qty);
                    var row = new OmsOrderLock
                    {
                        OrderId = target.OrderId,
                        OrderItemId = item.ItemId,
                        OrderNo = target.OrderNo,
                        ChannelSkuCode = bucket.Sku,
                        WarehouseCode = bucket.Wh,
                        Quantity = take,
                        Status = "held",
                        LockedAt = now,
                        ExpiresAt = pending,
                        ParentLockId = bucket.LockId,
                        SourceOperationId = groupNo,
                        AllocationRuleId = bucket.RuleId,
                        OperatorName = operatorName,
                    };
                    db.OrderLocks.Add(row);
                    created.Add(row);
                    bucket.Qty -= take;
                    need -= take;
                }
                if (need > 0) return new($"锁库凭证不足：SKU {item.ChannelSkuCode} 缺少 {need} 件", null);
            }
        }
        if (buckets.Any(b => b.Qty > 0)) return new("锁库凭证未完全转移", null);

        var after = created.GroupBy(l => (l.ChannelSkuCode, l.WarehouseCode))
            .ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        if (before.Count != after.Count || before.Any(kv => !after.TryGetValue(kv.Key, out var q) || q != kv.Value))
            return new("锁库凭证 SKU×仓守恒校验失败", null);

        var reason = action == "merge" ? "order_merged" : "order_split";
        foreach (var l in held)
        {
            var old = l.Status;
            l.Status = "transferred";
            l.ClosedAt = now;
            l.ReleaseReason = reason;
            l.OperatorName = operatorName;
            orderLocks.WriteEvent(l, "transfer", old, "transferred", reason, operatorName, groupNo, new { action });
        }
        await db.SaveChangesAsync();
        foreach (var l in created)
            orderLocks.WriteEvent(l, "lock", null, "held", action == "merge" ? "合单转移" : "拆单转移",
                operatorName, groupNo, new { parentLockId = l.ParentLockId });
        await db.SaveChangesAsync();

        return new(null, new { movedLocks = created.Count, movedQty = created.Sum(l => l.Quantity), groupNo });
    }

    private sealed class LockBucket(OmsOrderLock row)
    {
        public long LockId { get; } = row.LockId;
        public string Sku { get; } = row.ChannelSkuCode;
        public string Wh { get; } = row.WarehouseCode;
        public int Qty { get; set; } = row.Quantity;
        public DateTime? ExpiresAt { get; } = row.ExpiresAt;
        public long? RuleId { get; } = row.AllocationRuleId;
    }

    private sealed record LockTransferResult(string? Error, object? Snapshot);

    private async Task<string?> ResolveOperatorNameAsync(long operatorId)
    {
        // 未配置 UMC 地址时不做网络探测（测试与离线演示直接留空，不伪造操作人）
        var hasUmc = new[] { "Webhooks:UmcBaseUrl", "services:umc-api:http:0", "services:umc-api:https:0", "Umc:BaseUrl" }
            .Any(k => !string.IsNullOrWhiteSpace(config[k]));
        if (!hasUmc) return null;
        try
        {
            var snapshot = await umc.GetAsync(operatorId);
            return snapshot?.NickName ?? snapshot?.UserName;
        }
        catch { return null; }
    }

    private static OmsOrderItem CopyLine(OmsOrderItem src) => new()
    {
        ChannelSkuCode = src.ChannelSkuCode,
        PlmProductId = src.PlmProductId,
        ProductName = src.ProductName,
        Spec = src.Spec,
        Quantity = src.Quantity,
        UnitPrice = src.UnitPrice,
        Amount = src.Amount,
        IsGift = src.IsGift,
        SourceRuleId = src.SourceRuleId,
    };

    private static void MergeLineInto(OmsOrder target, OmsOrderItem src)
    {
        var existing = target.Items.FirstOrDefault(x =>
            x.IsGift == src.IsGift &&
            x.ChannelSkuCode.Equals(src.ChannelSkuCode, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.Quantity += src.Quantity;
            existing.Amount += src.Amount;
            if (!src.IsGift)
                existing.UnitPrice = existing.Quantity == 0 ? 0 : Math.Round(existing.Amount / existing.Quantity, 2);
            return;
        }
        target.Items.Add(CopyLine(src));
    }

    private static string? AppendRemark(string? old, string extra) =>
        string.IsNullOrWhiteSpace(old) ? extra : $"{old} | {extra}";

    private static List<long> ParseIds(string json)
    {
        try { return JsonSerializer.Deserialize<List<long>>(json) ?? []; }
        catch { return []; }
    }
}

public record MergeOrderInput(List<long> OrderIds, string? Reason, string? ClientRequestId);
public record SplitGroupInput(List<long> ItemIds);
public record SplitOrderInput(List<SplitGroupInput> Groups, string? Reason, string? ClientRequestId);

public record OrderLineageDto(
    long LineageId, string OperationId, string Action, string GroupNo,
    List<long> SourceOrderIds, List<long> ResultOrderIds,
    List<string> SourceOrderNos, List<string> ResultOrderNos,
    string? Reason, long OperatorId, string? OperatorName, string SnapshotJson, DateTime CreatedAt);
