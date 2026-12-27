using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>
/// 订单层人工拆合单的硬边界与守恒校验。
/// 只允许 created/paid 且未下推 WMS 的订单：processing 之后一律交给 WMS CB-24，
/// 避免两个系统同时改单。拆合单只重组明细归属，不改 SKU 总量与金额总量。
/// </summary>
public static class OrderSplitMergeValidator
{
    public static readonly string[] AllowedStatuses = ["created", "paid"];

    /// <summary>合单前置校验：返回 null 表示通过，否则返回可展示给用户的中文原因。</summary>
    public static string? ValidateMerge(IReadOnlyList<OmsOrder> orders)
    {
        if (orders.Count < 2) return "合单至少需要选择 2 张订单";
        var first = orders[0];
        for (var i = 0; i < orders.Count; i++)
        {
            var err = ValidateOperable(orders[i], "合单");
            if (err != null) return err;
            var o = orders[i];
            if (o.Status != first.Status) return "订单支付状态不一致，不能合单";
            if (o.ShopId != first.ShopId) return "只能合并同一店铺的订单";
            if (!string.Equals(Norm(o.CustomerName), Norm(first.CustomerName), StringComparison.Ordinal))
                return "只能合并同一买家的订单";
            if (!string.Equals(Norm(o.ShipAddress), Norm(first.ShipAddress), StringComparison.Ordinal))
                return "只能合并同一收货地址的订单";
            if (!string.Equals(Norm(o.WarehouseCode), Norm(first.WarehouseCode), StringComparison.Ordinal))
                return "只能合并同一分配仓库的订单";
            if (!string.Equals(Norm(o.Currency), Norm(first.Currency), StringComparison.OrdinalIgnoreCase))
                return "只能合并同一币种的订单";
        }
        return null;
    }

    /// <summary>
    /// 拆单前置校验：groups 为若干明细 ID 分组，必须覆盖原单全部明细且不重复、不切分单行数量。
    /// </summary>
    public static string? ValidateSplit(OmsOrder order, IReadOnlyList<IReadOnlyList<long>> groups)
    {
        var err = ValidateOperable(order, "拆单");
        if (err != null) return err;
        if (order.Items.Count == 0) return "订单没有明细，无法拆单";
        if (groups.Count < 2) return "拆单至少需要 2 个分组";
        if (groups.Any(g => g.Count == 0)) return "拆单分组不能为空";

        var allIds = order.Items.Select(i => i.ItemId).ToHashSet();
        var seen = new HashSet<long>();
        foreach (var id in groups.SelectMany(g => g))
        {
            if (!allIds.Contains(id)) return $"明细 {id} 不属于该订单";
            if (!seen.Add(id)) return $"明细 {id} 被重复分配到多个分组";
        }
        if (seen.Count != allIds.Count) return "拆单必须覆盖原单全部明细（一期不支持按数量切分单行）";
        return null;
    }

    /// <summary>SKU 数量、非赠品总额、已付金额三项守恒断言。</summary>
    public static string? AssertConservation(
        IReadOnlyList<OmsOrderItem> before,
        IReadOnlyList<OmsOrderItem> after,
        decimal beforeTotal, decimal afterTotal,
        decimal beforePaid, decimal afterPaid)
    {
        var beforeSku = SkuQuantities(before);
        var afterSku = SkuQuantities(after);
        if (beforeSku.Count != afterSku.Count)
            return "拆合单后 SKU 种类不守恒";
        foreach (var (key, qty) in beforeSku)
        {
            if (!afterSku.TryGetValue(key, out var afterQty) || afterQty != qty)
                return $"SKU {key} 数量不守恒（{qty} → {(afterSku.TryGetValue(key, out var v) ? v : 0)}）";
        }
        if (Math.Round(beforeTotal, 2) != Math.Round(afterTotal, 2))
            return $"订单金额不守恒（{beforeTotal} → {afterTotal}）";
        if (Math.Round(beforePaid, 2) != Math.Round(afterPaid, 2))
            return $"已付金额不守恒（{beforePaid} → {afterPaid}）";
        return null;
    }

    /// <summary>按各结果单非赠品总额比例分摊已付金额，尾差归最后一张，保证严格守恒。</summary>
    public static List<decimal> AllocatePaidAmount(decimal paidAmount, IReadOnlyList<decimal> totals)
    {
        var result = new List<decimal>(totals.Count);
        if (totals.Count == 0) return result;
        var sum = totals.Sum();
        if (paidAmount <= 0 || sum <= 0)
        {
            for (var i = 0; i < totals.Count; i++) result.Add(0m);
            return result;
        }
        var allocated = 0m;
        for (var i = 0; i < totals.Count; i++)
        {
            if (i == totals.Count - 1)
            {
                result.Add(Math.Round(paidAmount - allocated, 2));
            }
            else
            {
                var part = Math.Round(paidAmount * totals[i] / sum, 2);
                result.Add(part);
                allocated += part;
            }
        }
        return result;
    }

    public static decimal NonGiftTotal(IEnumerable<OmsOrderItem> items) =>
        items.Where(i => !i.IsGift).Sum(i => i.Amount);

    public static Dictionary<string, decimal> SkuQuantities(IEnumerable<OmsOrderItem> items) =>
        items.GroupBy(i => $"{(i.IsGift ? "GIFT:" : "")}{i.ChannelSkuCode.Trim()}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity), StringComparer.OrdinalIgnoreCase);

    private static string? ValidateOperable(OmsOrder order, string action)
    {
        if (!AllowedStatuses.Contains(order.Status))
            return $"订单 {order.OrderNo} 状态为 {order.Status}，{action}仅支持 created/paid";
        if (order.WmsOutboundOrderId.HasValue)
            return $"订单 {order.OrderNo} 已下推 WMS，请到 WMS 出库拦截处理";
        return null;
    }

    private static string Norm(string? value) => (value ?? string.Empty).Trim();
}
