using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusOMS.Api.Channels;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>
/// FR-05/FR-06 库存反向同步编排：WMS 库存变动写入 OMS 库存账，
/// 按启用的 sync 规则汇总可售库存，再通过 IChannelAdapter.PushStockAsync 回写渠道。
/// 每次回写都落 oms_inventory_sync_event：成功记 success，失败进 pending 重试队列（不丢事件）。
/// </summary>
public class     InventorySyncService(
    OmsDbContext db,
    InventoryRuleService rules,
    IInventoryPushClient channelSync,
    ILogger<InventorySyncService> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    /// <summary>WMS 库存变动入口：单个 SKU+仓库的可售数量覆盖更新。</summary>
    public async Task<(bool ok, string message)> ApplyWmsStockAsync(
        string skuCode, string warehouseCode, int availableQty, long? plmProductId = null)
    {
        var ok = await rules.UpsertStockAsync(
            new InventoryStockInput(skuCode, plmProductId, warehouseCode, availableQty, 0), "wms");
        if (ok.ok)
            logger.LogInformation("[inventory-sync] WMS stock applied: sku={Sku} wh={Wh} qty={Qty}",
                skuCode, warehouseCode, availableQty);
        return ok;
    }

    /// <summary>
    /// CB-17 多渠道库存共享防超卖：WMS 按 PLM 商品 + 仓推送可售库存，
    /// OMS 按 SKU 映射展开到该商品的全部渠道 SKU，**覆盖**（非累加）每个渠道在该仓的库存账，
    /// 保证同一份实物库存被多渠道共享时不会出现超卖。
    /// </summary>
    public async Task<(bool ok, string message, int affected)> ApplyWmsStockByPlmAsync(
        long plmProductId, string warehouseCode, int availableQty,
        string? stockType = null, int inTransitQty = 0, string? countryCode = null)
    {
        if (plmProductId <= 0) return (false, "PLM 商品 ID 无效", 0);
        if (string.IsNullOrWhiteSpace(warehouseCode)) return (false, "仓库编码不能为空", 0);
        if (availableQty < 0 || inTransitQty < 0) return (false, "库存数量不能为负数", 0);

        var type = string.IsNullOrWhiteSpace(stockType) ? "duty_paid" : stockType.Trim().ToLowerInvariant();
        // 只有完税可售库存才回写渠道；保税/待检/不良/退货库存一律不计入可售。
        var sellableQty = type == "duty_paid" ? availableQty : 0;
        var skus = await db.SkuMappings.Where(x => x.PlmProductId == plmProductId)
            .Select(x => x.ChannelSkuCode).Distinct().ToListAsync();
        if (skus.Count == 0) return (false, $"PLM {plmProductId} 未配置渠道 SKU 映射", 0);

        var wh = warehouseCode.Trim();
        var now = DateTime.UtcNow;
        var affected = 0;
        foreach (var sku in skus)
        {
            var row = await db.InventoryStocks.FirstOrDefaultAsync(x => x.ChannelSkuCode == sku && x.WarehouseCode == wh);
            if (row is null)
            {
                row = new OmsInventoryStock
                {
                    ChannelSkuCode = sku, WarehouseCode = wh, PlmProductId = plmProductId,
                    UpdatedAt = now,
                };
                db.InventoryStocks.Add(row);
            }
            // 覆盖而非累加：多渠道看到的是同一份 WMS 可售库存。
            row.AvailableQty = sellableQty;
            row.StockType = type;
            row.InTransitQty = inTransitQty;
            row.CountryCode = countryCode;
            row.PlmProductId = plmProductId;
            row.UpdatedAt = now;
            affected++;
        }
        await db.SaveChangesAsync();
        logger.LogInformation("[inventory-share] WMS pushed plm={Plm} wh={Wh} sellable={Qty} transit={Transit} -> {Count} channel skus",
            plmProductId, wh, sellableQty, inTransitQty, affected);
        return (true, "ok", affected);
    }

    /// <summary>按 sync 规则汇总指定店铺渠道可售库存并回写。返回每个 SKU 的回写结果。</summary>
    public async Task<List<StockSyncResult>> PushToChannelAsync(long shopId, List<string>? skuCodes = null)
    {
        var shop = await db.Shops.Include(s => s.Channel)
            .FirstOrDefaultAsync(s => s.ShopId == shopId)
            ?? throw new InvalidOperationException($"店铺 {shopId} 不存在");
        var (items, ruleId) = await AggregateAsync(shopId, shop.ChannelId, skuCodes);
        if (items.Count == 0) return new List<StockSyncResult>();

        var (success, message) = await channelSync.PushStockAsync(shopId, items);
        var now = DateTime.UtcNow;
        // 每个 SKU 落一条事件；失败进入 pending 队列由后台 worker 重试
        foreach (var item in items)
        {
            db.InventorySyncEvents.Add(new OmsInventorySyncEvent
            {
                ShopId = shopId,
                ChannelSkuCode = item.ChannelSkuCode,
                Quantity = item.Quantity,
                Status = success ? "success" : "pending",
                NextRetryAt = success ? null : now,
                ErrorMessage = success ? null : message,
                RuleId = ruleId,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }
        await db.SaveChangesAsync();

        if (success)
            logger.LogInformation("[inventory-sync] pushed {Count} skus to shop={ShopId}", items.Count, shopId);
        else
            logger.LogWarning("[inventory-sync] push failed shop={ShopId}: {Message} ({Count} events queued)",
                shopId, message, items.Count);

        return items.Select(i => new StockSyncResult(i.ChannelSkuCode, i.Quantity, success, message)).ToList();
    }

    /// <summary>
    /// 重试单条事件：重新汇总该 SKU 的当前可售库存（而非使用事件快照数量），避免用旧数据回写。
    /// 失败时抛异常，由重试协调器按退避策略更新事件状态。
    /// </summary>
    public async Task RetryEventAsync(long eventId, CancellationToken ct = default)
    {
        var ev = await db.InventorySyncEvents.FirstOrDefaultAsync(x => x.EventId == eventId, ct)
                 ?? throw new InvalidOperationException($"回写事件 {eventId} 不存在");
        var shop = await db.Shops.Include(s => s.Channel)
            .FirstOrDefaultAsync(s => s.ShopId == ev.ShopId, ct)
            ?? throw new InvalidOperationException($"店铺 {ev.ShopId} 不存在");

        var (items, _) = await AggregateAsync(ev.ShopId, shop.ChannelId, [ev.ChannelSkuCode]);
        var item = items.FirstOrDefault();
        var quantity = item?.Quantity ?? 0;
        var (success, message) = await channelSync.PushStockAsync(ev.ShopId,
            [new ChannelStockSyncItem(ev.ChannelSkuCode, quantity)], ct);
        if (!success)
            throw new InvalidOperationException(message ?? "渠道库存回写失败");

        ev.Status = "success";
        ev.Quantity = quantity;
        ev.ErrorMessage = null;
        ev.NextRetryAt = null;
        ev.LeaseUntil = null;
        ev.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("[inventory-sync] retry ok event={EventId} sku={Sku} qty={Qty}",
            eventId, ev.ChannelSkuCode, quantity);
    }

    /// <summary>按 sync 规则汇总可售库存；返回汇总结果与命中的最高优先级规则。</summary>
    private async Task<(List<ChannelStockSyncItem> items, long? ruleId)> AggregateAsync(
        long shopId, long channelId, List<string>? skuCodes)
    {
        var syncRules = await db.InventorySyncRules
            .Where(r => r.IsActive && r.RuleType == "sync"
                     && (r.ShopId == null || r.ShopId == shopId)
                     && (r.ChannelId == null || r.ChannelId == channelId))
            .OrderByDescending(r => r.Priority).ThenBy(r => r.RuleId)
            .ToListAsync();

        // 无 sync 规则时按全量库存汇总（兼容未配置规则的店铺）
        var warehouses = new List<string>();
        long? ruleId = null;
        if (syncRules.Count > 0)
        {
            foreach (var rule in syncRules)
            {
                InventoryRuleActions act;
                try
                {
                    act = JsonSerializer.Deserialize<InventoryRuleActions>(rule.ActionsJson, JsonOpts)
                          ?? new InventoryRuleActions();
                }
                catch { act = new InventoryRuleActions(); }
                foreach (var wh in act.WarehousePriority ?? new List<string>())
                    if (!string.IsNullOrWhiteSpace(wh) && !warehouses.Contains(wh)) warehouses.Add(wh);
            }
            ruleId = syncRules.First().RuleId;
        }
        if (warehouses.Count == 0)
            warehouses = await db.InventoryStocks.Select(s => s.WarehouseCode).Distinct().ToListAsync();

        var q = db.InventoryStocks.AsQueryable();
        if (warehouses.Count > 0) q = q.Where(s => warehouses.Contains(s.WarehouseCode));
        if (skuCodes != null && skuCodes.Count > 0) q = q.Where(s => skuCodes.Contains(s.ChannelSkuCode));
        // CB-17 防超卖：仅完税可售库存参与渠道回写，保税/待检/不良/退货库存不可售。
        q = q.Where(s => s.StockType == "duty_paid");
        var rows = await q.ToListAsync();

        var items = rows.GroupBy(s => s.ChannelSkuCode)
            // CB-17 防超卖：可售 = 账面 - 锁定 - 在途（在途不可重复承诺给渠道）。
            .Select(g => new ChannelStockSyncItem(g.Key,
                g.Sum(s => Math.Max(0, s.AvailableQty - s.LockedQty - s.InTransitQty))))
            .ToList();
        return (items, ruleId);
    }
}

public record StockSyncResult(string ChannelSkuCode, int Quantity, bool Success, string Message);
