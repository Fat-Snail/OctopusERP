using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Services;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

public class OrderService(OmsDbContext db, IHttpClientFactory httpFactory, IConfiguration config,
    ILogger<OrderService> logger, OrderRuleService rules, InventoryRuleService inventory, RiskService risk,
    UmcUserService umc, OrderLockService orderLocks)
{
    /// <summary>
    /// 订单列表多条件筛选。所有条件可叠加；keyword 覆盖订单号/平台单号/客户名/电话，
    /// 日期按自然日闭区间（含结束日全天），渠道通过店铺表间接过滤。
    /// <paramref name="scopeCreatedBy"/> 为服务端强制的数据范围（非 null 时只返回该业务员订单），
    /// 与前端传入的 <paramref name="createdBy"/> 取交集，且不受前端传参绕过。
    /// </summary>
    public async Task<(List<OmsOrder> rows, int total)> GetListAsync(
        long? shopId, string? status, int pageNum, int pageSize,
        string? keyword = null, long? channelId = null,
        DateTime? dateFrom = null, DateTime? dateTo = null,
        string? orderType = null, long? createdBy = null, IReadOnlyList<long>? scopeCreatedBy = null,
        string? rules = null, string? sortBy = null, string? sortDir = null, string? sortPreset = null)
    {
        var q = db.Orders.Include(x => x.Items).AsQueryable();
        if (shopId.HasValue) q = q.Where(x => x.ShopId == shopId.Value);
        if (!string.IsNullOrEmpty(status)) q = q.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();
            q = q.Where(x => x.OrderNo.Contains(k) || x.ExternalOrderNo.Contains(k)
                || (x.PlatformOrderNo != null && x.PlatformOrderNo.Contains(k))
                || x.CustomerName.Contains(k)
                || (x.CustomerPhone != null && x.CustomerPhone.Contains(k)));
        }
        if (channelId.HasValue)
            q = q.Where(x => db.Shops.Any(s => s.ShopId == x.ShopId && s.ChannelId == channelId.Value));
        if (dateFrom.HasValue) q = q.Where(x => x.OrderDate >= dateFrom.Value.Date);
        if (dateTo.HasValue) q = q.Where(x => x.OrderDate < dateTo.Value.Date.AddDays(1));
        if (!string.IsNullOrEmpty(orderType)) q = q.Where(x => x.OrderType == orderType);
        if (createdBy.HasValue) q = q.Where(x => x.CreatedBy == createdBy.Value);
        // 服务端强制数据范围：优先级高于前端 createdBy，业务员无法传入他人 ID 绕过
        if (scopeCreatedBy is not null)
            q = scopeCreatedBy.Count == 0 ? q.Where(_ => false) : q.Where(x => scopeCreatedBy.Contains(x.CreatedBy));
        // 自定义筛选：服务端白名单表达式，非法规则忽略；在数据范围过滤之后叠加，无法越权
        var expr = DynamicFilterBuilder.Build<OmsOrder>(DynamicFilterBuilder.Parse(rules), OmsFilterSpecs.Orders);
        if (expr is not null) q = q.Where(expr);
        var total = await q.CountAsync();
        var ordered = ApplyOrder(q, sortBy, sortDir, sortPreset);
        var rows = await ordered.Skip((pageNum - 1) * pageSize).Take(pageSize).ToListAsync();
        await umc.FillOperatorsAsync(rows);
        return (rows, total);
    }

    /// <summary>
    /// 订单列表排序（白名单字段，未识别值回落默认「下单时间倒序」）。
    /// 单列：sortBy = orderDate / dueAt / shippedAt / completedAt，sortDir = asc|desc；
    /// 组合排序样板（一级「是否已履约」，二级时间，三级下单时间兜底）：
    ///   due-soon      = 最近到期 · 未履约优先（未履约按履约截止时间升序，越近越靠前）
    ///   due-late      = 最晚到期 · 未履约优先（未履约按履约截止时间降序）
    ///   shipped-recent = 最近履约 · 已履约优先（已履约按发货时间降序）
    /// 时间字段为空的行统一排在有值行之后，避免空值抢占头部。
    /// </summary>
    private static IQueryable<OmsOrder> ApplyOrder(IQueryable<OmsOrder> q, string? sortBy, string? sortDir, string? sortPreset)
    {
        var asc = string.Equals(sortDir, "asc", StringComparison.OrdinalIgnoreCase);
        switch ((sortPreset ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "due-soon":
                return q.OrderBy(x => x.ShippedAt != null || x.Status == "shipped" || x.Status == "completed")
                        .ThenBy(x => x.FulfillmentDueAt == null)
                        .ThenBy(x => x.FulfillmentDueAt)
                        .ThenByDescending(x => x.OrderDate);
            case "due-late":
                return q.OrderBy(x => x.ShippedAt != null || x.Status == "shipped" || x.Status == "completed")
                        .ThenBy(x => x.FulfillmentDueAt == null)
                        .ThenByDescending(x => x.FulfillmentDueAt)
                        .ThenByDescending(x => x.OrderDate);
            case "shipped-recent":
                return q.OrderBy(x => x.ShippedAt == null && x.Status != "shipped" && x.Status != "completed")
                        .ThenBy(x => x.ShippedAt == null)
                        .ThenByDescending(x => x.ShippedAt)
                        .ThenByDescending(x => x.OrderDate);
        }
        return sortBy?.Trim().ToLowerInvariant() switch
        {
            "orderdate" => asc
                ? q.OrderBy(x => x.OrderDate).ThenBy(x => x.OrderId)
                : q.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.OrderId),
            "dueat" => asc
                ? q.OrderBy(x => x.FulfillmentDueAt == null).ThenBy(x => x.FulfillmentDueAt).ThenByDescending(x => x.OrderDate)
                : q.OrderBy(x => x.FulfillmentDueAt == null).ThenByDescending(x => x.FulfillmentDueAt).ThenByDescending(x => x.OrderDate),
            "shippedat" => asc
                ? q.OrderBy(x => x.ShippedAt == null).ThenBy(x => x.ShippedAt).ThenByDescending(x => x.OrderDate)
                : q.OrderBy(x => x.ShippedAt == null).ThenByDescending(x => x.ShippedAt).ThenByDescending(x => x.OrderDate),
            "completedat" => asc
                ? q.OrderBy(x => x.CompletedAt == null).ThenBy(x => x.CompletedAt).ThenByDescending(x => x.OrderDate)
                : q.OrderBy(x => x.CompletedAt == null).ThenByDescending(x => x.CompletedAt).ThenByDescending(x => x.OrderDate),
            _ => q.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.OrderId),
        };
    }

    /// <summary>调整订单履约截止时间（传 null 表示清空）。</summary>
    public async Task<(OmsOrder? order, string? error)> UpdateFulfillmentDueAsync(long id, DateTime? dueAt)
    {
        var order = await db.Orders.FirstOrDefaultAsync(x => x.OrderId == id);
        if (order is null) return (null, "订单不存在");
        order.FulfillmentDueAt = dueAt;
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (order, null);
    }

    public async Task<OmsOrder?> GetByIdAsync(long id)
    {
        var order = await db.Orders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OrderId == id);
        if (order is not null) await umc.FillOperatorsAsync([order]);
        return order;
    }

    /// <summary>从渠道平台拉单（或人工录入），并执行 FR-04 订单规则</summary>
    public async Task<(OmsOrder? order, string? error)> CreateAsync(CreateOrderInput input, long createdBy)
    {
        var shop = await db.Shops.FirstOrDefaultAsync(x => x.ShopId == input.ShopId);
        if (shop == null) return (null, "店铺不存在");
        if (input.Items == null || input.Items.Count == 0) return (null, "明细不能为空");

        // 幂等：(ShopId, ExternalOrderNo) 唯一；拆单子单用 外部单号-序号，也要一并识别
        if (!string.IsNullOrEmpty(input.ExternalOrderNo))
        {
            var existing = await db.Orders.FirstOrDefaultAsync(x => x.ShopId == input.ShopId && x.ExternalOrderNo == input.ExternalOrderNo);
            if (existing != null) return (existing, null);
            var prefix = input.ExternalOrderNo + "-";
            var splitExisting = await db.Orders.FirstOrDefaultAsync(x =>
                x.ShopId == input.ShopId && x.SplitGroup != null && x.ExternalOrderNo.StartsWith(prefix));
            if (splitExisting != null) return (splitExisting, null);
        }

        // FR-08：风控评估（黑名单直接拦截；异常规则按动作转人工复核）
        var riskDecision = await risk.EvaluateAsync(shop.ShopId, input,
            input.Items.Sum(i => i.Quantity * i.UnitPrice));
        if (riskDecision.Blocked) return (null, $"风控拦截：{riskDecision.Reason}");

        var channelId = shop.ChannelId;
        var skuCodes = input.Items.Select(i => i.ChannelSkuCode).Distinct().ToList();
        var mappings = await db.SkuMappings
            .Where(m => m.ChannelId == channelId && skuCodes.Contains(m.ChannelSkuCode))
            .ToDictionaryAsync(m => m.ChannelSkuCode, m => m.PlmProductId);

        // 上游下单已带 PLM 商品 ID（如独立站自 ERP 同步的目录）：登记渠道 SKU 映射，
        // 保证后续库存分配 / 反写 / 履约报表都能按 PLM 商品归属；已有映射保持权威不覆盖。
        foreach (var it in input.Items.Where(x => x.PlmProductId is > 0 && !mappings.ContainsKey(x.ChannelSkuCode)))
        {
            var plmId = it.PlmProductId!.Value;
            db.SkuMappings.Add(new OmsSkuMapping
            {
                ChannelId = channelId,
                ChannelSkuCode = it.ChannelSkuCode,
                PlmProductId = plmId,
                Note = "下单回写",
                CreatedAt = DateTime.UtcNow,
            });
            mappings[it.ChannelSkuCode] = plmId;
        }

        var totalAmount = input.Items.Sum(i => i.Quantity * i.UnitPrice);
        await using var tx = await db.Database.BeginTransactionAsync();
        var decision = await rules.EvaluateAsync(shop.ShopId, channelId, input, totalAmount);

        // FR-05：库存分配与锁定（启用规则时才生效；无规则维持原逻辑）
        var allocation = await inventory.AllocateAsync(shop.ShopId, channelId,
            input.Items.Select(i => new AllocationItem(i.ChannelSkuCode, i.Quantity)).ToList());
        if (allocation.Blocked) return (null, allocation.Message);
        if (allocation.ForcePresale)
        {
            // 转预售不锁任何库存，清掉分配明细避免生成无账面支撑的锁库凭证
            decision = decision with { IsPresale = true };
            allocation = allocation with { Allocations = new List<AllocationResult>() };
        }

        var now = DateTime.UtcNow;
        // 默认履约截止时间 = 下单时间 + 配置时效（小时），可在订单详情人工调整
        var defaultDueHours = config.GetValue<double?>("Oms:DefaultFulfillmentHours") ?? 48;

        // 合单：命中后把明细并入已有 created 订单，金额按非赠品行重算
        if (decision.MergeTarget != null)
        {
            var target = decision.MergeTarget;
            AppendItems(target, input.Items, mappings);
            target.TotalAmount = NonGiftTotal(target.Items);
            target.OrderType = "merged";
            target.WarehouseCode = allocation.PrimaryWarehouse;
            target.AllocationRuleId = allocation.RuleId;
            target.Remark = AppendRemark(target.Remark, input.ExternalOrderNo, decision.AppliedRuleIds);
            target.UpdatedAt = now;
            if (riskDecision.NeedsReview)
            {
                target.Status = "risk_hold";
                db.RiskReviews.Add(new OmsRiskReview
                {
                    OrderId = target.OrderId, Source = riskDecision.Source,
                    Reason = riskDecision.Reason, Status = "pending", CreatedAt = now,
                });
            }
            await db.SaveChangesAsync();
            var eligible = input.Items
                .Select(it => target.Items.FirstOrDefault(x => !x.IsGift &&
                    x.ChannelSkuCode.Equals(it.ChannelSkuCode, StringComparison.OrdinalIgnoreCase))?.ItemId)
                .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();
            await WriteOrderLocksAsync([target], allocation, now, "订单合单分配", eligible);
            await tx.CommitAsync();
            return (target, null);
        }

        var splitGroup = decision.ItemGroups.Count > 1 ? $"SPLIT-{Guid.NewGuid():N}" : null;
        var created = new List<OmsOrder>();
        for (var i = 0; i < decision.ItemGroups.Count; i++)
        {
            var group = decision.ItemGroups[i];
            var externalNo = string.IsNullOrEmpty(input.ExternalOrderNo)
                ? $"OMS-{Guid.NewGuid():N}"
                : splitGroup == null ? input.ExternalOrderNo : $"{input.ExternalOrderNo}-{i + 1}";

            var order = new OmsOrder
            {
                OrderNo = $"OMS-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}",
                ShopId = shop.ShopId,
                ChannelId = channelId,
                ExternalOrderNo = externalNo,
                CustomerName = input.CustomerName ?? "未知",
                CustomerPhone = input.CustomerPhone,
                ShipAddress = input.ShipAddress,
                PaidAmount = 0,
                Currency = shop.Currency ?? "CNY",
                Status = riskDecision.NeedsReview ? "risk_hold" : decision.IsPresale ? "presale" : "created",
                OrderType = splitGroup != null ? "split" : decision.IsPresale ? "presale" : "normal",
                SplitGroup = splitGroup,
                WarehouseCode = allocation.PrimaryWarehouse,
                AllocationRuleId = allocation.RuleId,
                OrderDate = input.OrderDate ?? now,
                FulfillmentDueAt = (input.OrderDate ?? now).AddHours(defaultDueHours),
                CreatedBy = createdBy,
                CreatedAt = now,
                UpdatedAt = now,
                Remark = AppendRemark(null, splitGroup == null ? input.ExternalOrderNo : externalNo, decision.AppliedRuleIds),
            };
            AppendItems(order, group, mappings);

            // 赠品只加在第一张单上；同 SKU 去重，金额恒为 0
            if (i == 0)
            {
                foreach (var gift in decision.Gifts)
                {
                    if (order.Items.Any(x => x.ChannelSkuCode.Equals(gift.SkuCode, StringComparison.OrdinalIgnoreCase))) continue;
                    mappings.TryGetValue(gift.SkuCode, out var giftProductId);
                    order.Items.Add(new OmsOrderItem
                    {
                        ChannelSkuCode = gift.SkuCode,
                        PlmProductId = giftProductId == 0 ? null : giftProductId,
                        ProductName = gift.ProductName,
                        Spec = gift.Spec,
                        Quantity = gift.Quantity,
                        UnitPrice = 0,
                        Amount = 0,
                        IsGift = true,
                        SourceRuleId = gift.RuleId,
                    });
                }
            }

            order.TotalAmount = NonGiftTotal(order.Items);
            db.Orders.Add(order);
            created.Add(order);
        }

        await db.SaveChangesAsync();
        await WriteOrderLocksAsync(created, allocation, now, "订单创建分配");

        // FR-08：命中风控规则（review 动作）→ 为每张子单生成人工复核任务
        if (riskDecision.NeedsReview)
        {
            foreach (var order in created)
            {
                db.RiskReviews.Add(new OmsRiskReview
                {
                    OrderId = order.OrderId,
                    Source = riskDecision.Source,
                    Reason = riskDecision.Reason,
                    Status = "pending",
                    CreatedAt = now,
                });
            }
            await db.SaveChangesAsync();
        }
        await tx.CommitAsync();
        return (created.First(), null);
    }

    /// <summary>为已落库的订单生成锁库凭证与 lock 事件（与订单创建同事务）。</summary>
    private async Task WriteOrderLocksAsync(IReadOnlyList<OmsOrder> orders, InventoryDecision allocation,
        DateTime now, string reason, IReadOnlyCollection<long>? eligibleItemIds = null)
    {
        var planned = orders.SelectMany(o => orderLocks.PlanLocks(o, allocation, now, eligibleItemIds)).ToList();
        if (planned.Count == 0) return;
        await db.SaveChangesAsync();
        foreach (var l in planned)
            orderLocks.WriteEvent(l, "lock", null, "held", reason, null, null,
                new { orderNo = l.OrderNo, ruleId = allocation.RuleId, expiresAt = l.ExpiresAt });
        await db.SaveChangesAsync();
    }

    /// <summary>支付完成（通常由渠道 webhook 触发）</summary>
    public async Task<(OmsOrder? order, string? error)> MarkPaidAsync(long orderId, decimal amount)
    {
        var order = await db.Orders.FindAsync(orderId);
        if (order == null) return (null, "订单不存在");
        if (order.Status == "cancelled" || order.Status == "refunded") return (null, "已取消/已退款的订单不能支付");

        order.PaidAmount = amount;
        // 预售单已付款也不能进入待发货，状态保持 presale，等 ActivatePresale 后再放行
        if (order.Status != "presale") order.Status = "paid";
        order.PaidAt = DateTime.UtcNow;
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await orderLocks.ClearExpiryAsync(orderId);
        return (order, null);
    }

    /// <summary>预售转正式：到货/有库存后由运营触发，进入 paid 后才能下推 WMS</summary>
    public async Task<(OmsOrder? order, string? error)> ActivatePresaleAsync(long orderId)
    {
        var order = await db.Orders.FindAsync(orderId);
        if (order == null) return (null, "订单不存在");
        if (order.Status != "presale") return (null, $"订单状态 {order.Status} 不是预售，无需激活");
        order.Status = "paid";
        order.OrderType = "normal";
        order.PresaleActivatedAt = DateTime.UtcNow;
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (order, null);
    }

    /// <summary>
    /// 下推 WMS 出库。只有 WMS 已幂等创建出库单并返回 outboundId 后才推进为 processing；
    /// 这样 WMS 超时或拒绝时订单仍为 paid，可由用户安全重试。
    /// </summary>
    public async Task<(OmsOrder? order, string? error)> PushToWmsAsync(long orderId)
    {
        var order = await db.Orders.Include(x => x.Items).FirstOrDefaultAsync(x => x.OrderId == orderId);
        if (order == null) return (null, "订单不存在");
        if (order.Status == "processing" && order.WmsOutboundOrderId.HasValue) return (order, null);
        if (order.Status != "paid") return (null, $"订单状态 {order.Status} 不能下推 WMS");

        var baseUrl = config["Webhooks:WmsBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl))
            return (null, "未配置 WMS 地址，无法下推出库");

        try
        {
            var secret = config["Webhooks:WmsSecret"] ?? "";
            var payload = new
            {
                omsOrderId = order.OrderId,
                orderNo = order.OrderNo,
                warehouseCode = order.WarehouseCode,
                recipient = order.CustomerName,
                shipAddress = order.ShipAddress,
                destinationCountry = order.DestinationCountry,
                currencyCode = order.CurrencyCode ?? order.Currency,
                createdBy = order.CreatedBy,
                remark = order.Remark,
                items = order.Items.Select(it => new
                {
                    plmProductId = it.PlmProductId ?? 0,
                    productName = it.ProductName,
                    spec = it.Spec,
                    quantity = it.Quantity,
                }).ToList(),
            };
            var json = JsonSerializer.Serialize(payload);
            using var client = httpFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            using var req = new HttpRequestMessage(HttpMethod.Post,
                    $"{baseUrl.TrimEnd('/')}/api/webhook/oms-create-outbound")
                { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("X-Wms-Signature", $"sha256={ComputeHmac(json, secret)}");

            using var resp = await client.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("OMS → WMS 创建出库单失败 HTTP {Status}, order={OrderId}",
                    (int)resp.StatusCode, order.OrderId);
                return (null, $"WMS 创建出库单失败（HTTP {(int)resp.StatusCode}）");
            }

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            if (!root.TryGetProperty("code", out var code) || code.GetInt32() != 200)
            {
                var msg = root.TryGetProperty("msg", out var m) ? m.GetString() : "WMS 返回异常";
                return (null, $"WMS 未创建出库单：{msg}");
            }
            if (!root.TryGetProperty("data", out var data)
                || !data.TryGetProperty("outboundId", out var idEl)
                || !idEl.TryGetInt64(out var outboundId) || outboundId <= 0)
                return (null, "WMS 响应缺少出库单 ID");

            order.Status = "processing";
            order.WmsOutboundOrderId = outboundId;
            order.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await orderLocks.ReleaseAsync(orderId, "wms_consumed", action: "consume");
            return (order, null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "OMS → WMS 创建出库单失败, order={OrderId}", order.OrderId);
            return (null, "WMS 暂不可用，订单仍保持待下推，可稍后重试");
        }
    }

    /// <summary>WMS 发货回调 → 标记 shipped</summary>
    public async Task<(OmsOrder? order, string? error)> MarkShippedAsync(long orderId, long? wmsOutboundOrderId)
    {
        var order = await db.Orders.FindAsync(orderId);
        if (order == null) return (null, "订单不存在");
        order.Status = "shipped";
        order.ShippedAt = DateTime.UtcNow;
        order.WmsOutboundOrderId = wmsOutboundOrderId;
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (order, null);
    }

    public async Task<(OmsOrder? order, string? error)> CancelAsync(long orderId, string reason)
    {
        var order = await db.Orders.FindAsync(orderId);
        if (order == null) return (null, "订单不存在");
        if (order.Status is "shipped" or "completed") return (null, "已发货/已完成的订单不能直接取消");
        order.Status = "cancelled";
        order.Remark = reason;
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await orderLocks.ReleaseAsync(orderId, "order_cancelled");
        return (order, null);
    }

    private static decimal NonGiftTotal(IEnumerable<OmsOrderItem> items) =>
        items.Where(i => !i.IsGift).Sum(i => i.Amount);

    private static void AppendItems(OmsOrder order, IEnumerable<CreateOrderItemInput> items,
        IReadOnlyDictionary<string, long> mappings)
    {
        foreach (var it in items)
        {
            // 明细自带 PLM 商品 ID 时优先采用（上游即 ERP 目录商品，不依赖渠道映射补齐）
            var plmProductId = it.PlmProductId is > 0
                ? it.PlmProductId.Value
                : mappings.TryGetValue(it.ChannelSkuCode, out var mapped) ? mapped : 0;
            // 合单时相同 SKU 累加数量，避免重复行
            var existing = order.Items.FirstOrDefault(x => !x.IsGift &&
                x.ChannelSkuCode.Equals(it.ChannelSkuCode, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                var mergedAmount = existing.Amount + it.Quantity * it.UnitPrice;
                var mergedQty = existing.Quantity + it.Quantity;
                existing.UnitPrice = mergedQty == 0 ? 0 : Math.Round(mergedAmount / mergedQty, 2);
                existing.Quantity = mergedQty;
                existing.Amount = mergedAmount;
                if (existing.PlmProductId is null && plmProductId > 0) existing.PlmProductId = plmProductId;
                continue;
            }
            order.Items.Add(new OmsOrderItem
            {
                ChannelSkuCode = it.ChannelSkuCode,
                PlmProductId = plmProductId == 0 ? null : plmProductId,
                ProductName = it.ProductName,
                Spec = it.Spec,
                Quantity = it.Quantity,
                UnitPrice = it.UnitPrice,
                Amount = it.Quantity * it.UnitPrice,
            });
        }
    }

    private static string? AppendRemark(string? old, string? externalNo, List<long> ruleIds)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(old)) parts.Add(old);
        if (!string.IsNullOrWhiteSpace(externalNo)) parts.Add($"来源单号:{externalNo}");
        if (ruleIds.Count > 0) parts.Add($"规则:{string.Join(",", ruleIds)}");
        return parts.Count == 0 ? null : string.Join(" | ", parts);
    }

    private static string ComputeHmac(string body, string secret)
    {
        var key = Encoding.UTF8.GetBytes(secret);
        var data = Encoding.UTF8.GetBytes(body);
        return Convert.ToHexString(System.Security.Cryptography.HMACSHA256.HashData(key, data)).ToLowerInvariant();
    }
}

public record CreateOrderInput(
    long ShopId,
    string? ExternalOrderNo,
    string? CustomerName,
    string? CustomerPhone,
    string? ShipAddress,
    DateTime? OrderDate,
    List<CreateOrderItemInput> Items);

public record CreateOrderItemInput(
    string ChannelSkuCode,
    string ProductName,
    string? Spec,
    decimal Quantity,
    decimal UnitPrice,
    long? PlmProductId = null);
