using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>
/// FR-05 库存分配规则引擎：按渠道/店铺/仓库优先级分配可售库存，超卖拦截或转预售。
/// 规则条件与动作以 JSON 存储（字段见 InventoryRuleConditions / InventoryRuleActions）。
/// 库存变更与订单状态在同一 DbContext 事务内提交，避免超卖。
/// </summary>
public class InventoryRuleService(OmsDbContext db, ILogger<InventoryRuleService> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private static readonly string[] AllowedTypes = ["allocate", "sync"];
    private static readonly string[] ShortageStrategies = ["presale", "block"];

    // ── 规则 CRUD（带版本与审计）────────────────────────────────────────

    public async Task<List<OmsInventorySyncRule>> ListAsync(long? shopId, string? ruleType, bool? isActive)
    {
        var q = db.InventorySyncRules.AsQueryable();
        if (shopId.HasValue) q = q.Where(x => x.ShopId == null || x.ShopId == shopId.Value);
        if (!string.IsNullOrEmpty(ruleType)) q = q.Where(x => x.RuleType == ruleType);
        if (isActive.HasValue) q = q.Where(x => x.IsActive == isActive.Value);
        return await q.OrderByDescending(x => x.Priority).ThenBy(x => x.RuleId).ToListAsync();
    }

    public Task<OmsInventorySyncRule?> GetAsync(long id) =>
        db.InventorySyncRules.FirstOrDefaultAsync(x => x.RuleId == id);

    public async Task<(OmsInventorySyncRule? rule, string? error)> CreateAsync(
        InventoryRuleInput input, string? operatorName = null)
    {
        var error = Validate(input);
        if (error != null) return (null, error);
        var now = DateTime.UtcNow;
        var rule = new OmsInventorySyncRule
        {
            RuleName = input.RuleName.Trim(),
            RuleType = input.RuleType.Trim(),
            ShopId = input.ShopId,
            ChannelId = input.ChannelId,
            Priority = input.Priority,
            IsActive = input.IsActive,
            ConditionsJson = NormalizeJson(input.ConditionsJson),
            ActionsJson = NormalizeJson(input.ActionsJson),
            Version = 1,
            Remark = input.Remark,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.InventorySyncRules.Add(rule);
        await db.SaveChangesAsync();
        await WriteAudit(rule, "create", operatorName);
        return (rule, null);
    }

    public async Task<(OmsInventorySyncRule? rule, string? error)> UpdateAsync(
        long id, InventoryRuleInput input, string? operatorName = null)
    {
        var rule = await GetAsync(id);
        if (rule == null) return (null, "规则不存在");
        var error = Validate(input);
        if (error != null) return (null, error);
        rule.RuleName = input.RuleName.Trim();
        rule.RuleType = input.RuleType.Trim();
        rule.ShopId = input.ShopId;
        rule.ChannelId = input.ChannelId;
        rule.Priority = input.Priority;
        rule.IsActive = input.IsActive;
        rule.ConditionsJson = NormalizeJson(input.ConditionsJson);
        rule.ActionsJson = NormalizeJson(input.ActionsJson);
        rule.Remark = input.Remark;
        rule.Version += 1;
        rule.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await WriteAudit(rule, "update", operatorName);
        return (rule, null);
    }

    public async Task<bool> DeleteAsync(long id, string? operatorName = null)
    {
        var rule = await GetAsync(id);
        if (rule == null) return false;
        await WriteAudit(rule, "delete", operatorName);
        db.InventorySyncRules.Remove(rule);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<List<OmsInventoryRuleAudit>> AuditAsync(long ruleId) =>
        await db.InventoryRuleAudits.Where(x => x.RuleId == ruleId)
            .OrderByDescending(x => x.AuditId).Take(100).ToListAsync();

    private async Task WriteAudit(OmsInventorySyncRule rule, string action, string? operatorName)
    {
        db.InventoryRuleAudits.Add(new OmsInventoryRuleAudit
        {
            RuleId = rule.RuleId,
            Action = action,
            Version = rule.Version,
            SnapshotJson = JsonSerializer.Serialize(new
            {
                rule.RuleId, rule.RuleName, rule.RuleType, rule.ShopId, rule.ChannelId,
                rule.Priority, rule.IsActive, rule.ConditionsJson, rule.ActionsJson,
                rule.Version, rule.Remark, rule.UpdatedAt,
            }, JsonOpts),
            Operator = operatorName ?? "system",
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    // ── 库存查询与分配 ──────────────────────────────────────────────────

    public async Task<List<OmsInventoryStock>> GetStocksAsync(string? skuCode = null)
    {
        var q = db.InventoryStocks.AsQueryable();
        if (!string.IsNullOrWhiteSpace(skuCode))
            q = q.Where(x => x.ChannelSkuCode == skuCode.Trim());
        return await q.OrderBy(x => x.WarehouseCode).ThenBy(x => x.ChannelSkuCode).ToListAsync();
    }

    public async Task<(bool ok, string message)> UpsertStockAsync(InventoryStockInput input, string? operatorName = null)
    {
        if (string.IsNullOrWhiteSpace(input.ChannelSkuCode) || string.IsNullOrWhiteSpace(input.WarehouseCode))
            return (false, "SKU 与仓库编码不能为空");
        if (input.AvailableQty < 0 || input.LockedQty < 0) return (false, "库存数量不能为负数");

        var row = await db.InventoryStocks.FirstOrDefaultAsync(x =>
            x.ChannelSkuCode == input.ChannelSkuCode.Trim() && x.WarehouseCode == input.WarehouseCode.Trim());
        var now = DateTime.UtcNow;
        if (row == null)
        {
            row = new OmsInventoryStock
            {
                ChannelSkuCode = input.ChannelSkuCode.Trim(),
                WarehouseCode = input.WarehouseCode.Trim(),
                PlmProductId = input.PlmProductId,
                AvailableQty = input.AvailableQty,
                LockedQty = input.LockedQty,
                UpdatedAt = now,
            };
            db.InventoryStocks.Add(row);
        }
        else
        {
            row.AvailableQty = input.AvailableQty;
            row.LockedQty = input.LockedQty;
            row.PlmProductId = input.PlmProductId ?? row.PlmProductId;
            row.UpdatedAt = now;
        }
        await db.SaveChangesAsync();
        logger.LogInformation("[inventory] upsert sku={Sku} wh={Wh} available={Available} by={Operator}",
            row.ChannelSkuCode, row.WarehouseCode, row.AvailableQty, operatorName ?? "system");
        return (true, "ok");
    }

    /// <summary>
    /// 为订单明细分配库存并在事务内锁定。调用方须在订单创建链路中使用返回的 decision，
    /// 成功后由仓储层统一提交（Allocations 已修改 tracked 实体）。
    /// </summary>
    public async Task<InventoryDecision> AllocateAsync(long shopId, long channelId,
        IReadOnlyList<AllocationItem> items, bool useTransaction = false)
    {
        var rules = await db.InventorySyncRules
            .Where(r => r.IsActive && r.RuleType == "allocate"
                     && (r.ShopId == null || r.ShopId == shopId)
                     && (r.ChannelId == null || r.ChannelId == channelId))
            .OrderByDescending(r => r.Priority).ThenBy(r => r.RuleId)
            .ToListAsync();

        if (rules.Count == 0)
            return InventoryDecision.NoRule();

        var rule = rules.FirstOrDefault(r => MatchesSku(r, items)) ?? rules[0];
        var cond = ParseConditions(rule.ConditionsJson);
        var action = ParseActions(rule.ActionsJson);

        var warehouses = action.WarehousePriority?.Where(w => !string.IsNullOrWhiteSpace(w)).ToList()
                         ?? new List<string>();
        if (warehouses.Count == 0) warehouses = ["DEFAULT"];

        var skuCodes = items.Where(i => !i.IsGift).Select(i => i.ChannelSkuCode).Distinct().ToList();
        var stocks = await db.InventoryStocks
            .Where(s => skuCodes.Contains(s.ChannelSkuCode) && warehouses.Contains(s.WarehouseCode))
            .ToListAsync();

        var decisions = new List<AllocationResult>();
        var locks = new List<(OmsInventoryStock stock, int qty)>();
        var shortage = false;

        foreach (var item in items.Where(i => !i.IsGift))
        {
            var need = (int)Math.Ceiling(item.Quantity);
            if (need <= 0) continue;
            var remaining = need;
            var picked = new List<WarehouseAllocation>();

            foreach (var wh in warehouses)
            {
                if (remaining <= 0) break;
                var stock = stocks.FirstOrDefault(s =>
                    s.ChannelSkuCode == item.ChannelSkuCode && s.WarehouseCode == wh);
                // 可售口径与 FR-06 渠道回写一致：账面 - 已锁 - 在途，避免锁定造成双扣
                if (stock == null || stock.StockType != "duty_paid") continue;
                var available = stock.AvailableQty - stock.LockedQty - stock.InTransitQty;
                if (available <= 0) continue;
                var take = Math.Min(available, remaining);
                picked.Add(new WarehouseAllocation(wh, take));
                locks.Add((stock, take));
                remaining -= take;
                // 单仓可用即满足；多仓开关决定是否继续拆
                if (!action.AllowMultiWarehouse) break;
            }

            if (remaining > 0) shortage = true;
            decisions.Add(new AllocationResult(item.ChannelSkuCode, need, picked, remaining));
        }

        var strategy = string.IsNullOrWhiteSpace(action.ShortageStrategy)
            ? "presale" : action.ShortageStrategy.Trim().ToLowerInvariant();
        if (!ShortageStrategies.Contains(strategy)) strategy = "presale";

        if (shortage && strategy == "block")
            return new InventoryDecision(false, "库存不足，下单被拦截", rule.RuleId, rule.Version,
                decisions, true, false, null);

        if (shortage && strategy == "presale")
            // 不足时整单转预售，不锁任何库存，等待到货后人工激活
            return new InventoryDecision(true, "库存不足，订单转预售", rule.RuleId, rule.Version,
                decisions, false, true, null);

        // 锁定库存（同一 DbContext 事务内由调用方 SaveChanges 提交）
        // AvailableQty 保持物理账面不变，只累加 LockedQty；释放只减 LockedQty，兑现才同时扣账面。
        foreach (var (stock, qty) in locks)
        {
            stock.LockedQty += qty;
            stock.UpdatedAt = DateTime.UtcNow;
        }
        var primaryWh = decisions.SelectMany(d => d.Allocations).FirstOrDefault()?.WarehouseCode;
        return new InventoryDecision(true, "ok", rule.RuleId, rule.Version,
            decisions, false, false, primaryWh);
    }

    private static bool MatchesSku(OmsInventorySyncRule rule, IReadOnlyList<AllocationItem> items)
    {
        var cond = ParseConditions(rule.ConditionsJson);
        if (cond.SkuCodes == null || cond.SkuCodes.Count == 0) return true;
        var codes = items.Select(i => i.ChannelSkuCode)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return cond.SkuCodes.Any(c => codes.Contains(c));
    }

    private static InventoryRuleConditions ParseConditions(string json) =>
        SafeParse<InventoryRuleConditions>(json) ?? new InventoryRuleConditions();

    private static InventoryRuleActions ParseActions(string json) =>
        SafeParse<InventoryRuleActions>(json) ?? new InventoryRuleActions();

    private static T? SafeParse<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, JsonOpts); }
        catch { return null; }
    }

    private static string NormalizeJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "{}";
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
            return json;
        }
        catch { throw new JsonException("ConditionsJson/ActionsJson 必须是 JSON 对象"); }
    }

    private static string? Validate(InventoryRuleInput input)
    {
        if (string.IsNullOrWhiteSpace(input.RuleName)) return "规则名称不能为空";
        if (!AllowedTypes.Contains(input.RuleType)) return "规则类型必须是 allocate/sync";
        try { NormalizeJson(input.ConditionsJson); NormalizeJson(input.ActionsJson); }
        catch (JsonException ex) { return ex.Message; }
        return null;
    }
}

// ── DTO / 规则模型 ─────────────────────────────────────────────────────

public record InventoryRuleInput(
    string RuleName,
    string RuleType,
    long? ShopId,
    long? ChannelId,
    int Priority,
    bool IsActive,
    string ConditionsJson,
    string ActionsJson,
    string? Remark = null);

public sealed record InventoryRuleConditions(
    List<string>? SkuCodes = null,
    int MinAvailableQty = 1);

public sealed record InventoryRuleActions(
    List<string>? WarehousePriority = null,
    bool AllowMultiWarehouse = true,
    string? ShortageStrategy = "presale");

public record AllocationItem(string ChannelSkuCode, decimal Quantity, bool IsGift = false);

public record WarehouseAllocation(string WarehouseCode, int Quantity);

public record AllocationResult(
    string ChannelSkuCode,
    int Requested,
    List<WarehouseAllocation> Allocations,
    int Shortage);

/// <summary>库存分配结果。NoRule 表示未启用规则，调用方维持原逻辑。</summary>
public sealed record InventoryDecision(
    bool Success,
    string Message,
    long? RuleId,
    int? RuleVersion,
    List<AllocationResult> Allocations,
    bool Blocked,
    bool ForcePresale,
    string? PrimaryWarehouse)
{
    public static InventoryDecision NoRule() =>
        new(true, "no active inventory rule", null, null, new List<AllocationResult>(), false, false, null);
}

public record InventoryStockInput(
    string ChannelSkuCode,
    long? PlmProductId,
    string WarehouseCode,
    int AvailableQty,
    int LockedQty);
