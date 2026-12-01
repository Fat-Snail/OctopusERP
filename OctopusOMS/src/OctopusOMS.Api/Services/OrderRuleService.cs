using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>
/// FR-04 订单规则引擎：合单 / 拆单 / 预售 / 赠品。
/// 规则条件与动作以 JSON 存储，避免每加一个维度就改表结构；字段定义见 RuleConditions / RuleActions。
/// </summary>
public class OrderRuleService(OmsDbContext db)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private static readonly string[] AllowedTypes = ["merge", "split", "presale", "gift"];

    public async Task<List<OmsOrderRule>> ListAsync(long? shopId, string? ruleType, bool? isActive)
    {
        var q = db.OrderRules.AsQueryable();
        if (shopId.HasValue) q = q.Where(x => x.ShopId == null || x.ShopId == shopId.Value);
        if (!string.IsNullOrEmpty(ruleType)) q = q.Where(x => x.RuleType == ruleType);
        if (isActive.HasValue) q = q.Where(x => x.IsActive == isActive.Value);
        return await q.OrderByDescending(x => x.Priority).ThenBy(x => x.RuleId).ToListAsync();
    }

    public Task<OmsOrderRule?> GetAsync(long id) => db.OrderRules.FirstOrDefaultAsync(x => x.RuleId == id);

    public async Task<(OmsOrderRule? rule, string? error)> CreateAsync(OrderRuleInput input)
    {
        var error = Validate(input);
        if (error != null) return (null, error);
        var now = DateTime.UtcNow;
        var rule = new OmsOrderRule
        {
            RuleName = input.RuleName.Trim(),
            RuleType = input.RuleType.Trim(),
            ShopId = input.ShopId,
            ChannelId = input.ChannelId,
            Priority = input.Priority,
            IsActive = input.IsActive,
            ConditionsJson = NormalizeJson(input.ConditionsJson),
            ActionsJson = NormalizeJson(input.ActionsJson),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.OrderRules.Add(rule);
        await db.SaveChangesAsync();
        return (rule, null);
    }

    public async Task<(OmsOrderRule? rule, string? error)> UpdateAsync(long id, OrderRuleInput input)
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
        rule.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (rule, null);
    }

    public async Task<bool> DeleteAsync(long id)
    {
        var rule = await GetAsync(id);
        if (rule == null) return false;
        db.OrderRules.Remove(rule);
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>按店铺/渠道筛选启用规则并按优先级执行，返回一次性决策。</summary>
    public async Task<RuleDecision> EvaluateAsync(long shopId, long channelId, CreateOrderInput input, decimal totalAmount)
    {
        var rules = await db.OrderRules
            .Where(r => r.IsActive && (r.ShopId == null || r.ShopId == shopId) && (r.ChannelId == null || r.ChannelId == channelId))
            .OrderByDescending(r => r.Priority).ThenBy(r => r.RuleId)
            .ToListAsync();

        var applied = new List<long>();
        var orderDate = input.OrderDate ?? DateTime.UtcNow;

        // 1) 合单：同买家同地址 + 时间窗内已有的 created 订单
        OmsOrder? mergeTarget = null;
        var mergeRule = rules.FirstOrDefault(r => r.RuleType == "merge");
        if (mergeRule != null)
        {
            var cond = ParseConditions(mergeRule.ConditionsJson);
            if (cond.SameCustomerAddress)
            {
                var window = cond.TimeWindowMinutes <= 0 ? 30 : cond.TimeWindowMinutes;
                mergeTarget = await db.Orders.Include(o => o.Items)
                    .Where(o => o.ShopId == shopId
                             && o.Status == "created"
                             && o.OrderType != "split"
                             && o.CustomerName == (input.CustomerName ?? "未知")
                             && o.CustomerPhone == input.CustomerPhone
                             && o.ShipAddress == input.ShipAddress
                             && o.OrderDate <= orderDate
                             && o.OrderDate >= orderDate.AddMinutes(-window))
                    .OrderByDescending(o => o.OrderDate)
                    .FirstOrDefaultAsync();
                if (mergeTarget != null) applied.Add(mergeRule.RuleId);
            }
        }

        // 2) 拆单：按件数 / 金额上限贪心分组，单项超限独占一组（不阻塞下单）
        var groups = new List<List<CreateOrderItemInput>> { input.Items.ToList() };
        var splitRule = rules.FirstOrDefault(r => r.RuleType == "split");
        if (splitRule != null)
        {
            var cond = ParseConditions(splitRule.ConditionsJson);
            if (cond.MaxItemsPerOrder.HasValue || cond.MaxAmountPerOrder.HasValue)
            {
                groups = SplitItems(input.Items, cond);
                if (groups.Count > 1) applied.Add(splitRule.RuleId);
            }
        }

        // 3) 预售：命中 SKU 清单的订单进入 presale 状态，不会被当成待发货
        var isPresale = false;
        var presaleRule = rules.FirstOrDefault(r => r.RuleType == "presale");
        if (presaleRule != null)
        {
            var cond = ParseConditions(presaleRule.ConditionsJson);
            if (MatchesSku(cond, input.Items) && MatchesAmount(cond, totalAmount))
            {
                isPresale = true;
                applied.Add(presaleRule.RuleId);
            }
        }

        // 4) 赠品：金额/SKU 条件命中后生成赠品行，金额为 0
        var gifts = new List<GiftSpec>();
        foreach (var rule in rules.Where(r => r.RuleType == "gift"))
        {
            var cond = ParseConditions(rule.ConditionsJson);
            var action = ParseActions(rule.ActionsJson);
            if (string.IsNullOrWhiteSpace(action.GiftSkuCode)) continue;
            if (!MatchesSku(cond, input.Items) || !MatchesAmount(cond, totalAmount)) continue;
            gifts.Add(new GiftSpec(action.GiftSkuCode, action.GiftProductName ?? "赠品",
                action.GiftSpec, action.GiftQuantity <= 0 ? 1 : action.GiftQuantity, rule.RuleId));
            applied.Add(rule.RuleId);
        }

        return new RuleDecision(mergeTarget, groups, isPresale, gifts, applied.Distinct().ToList());
    }

    private static List<List<CreateOrderItemInput>> SplitItems(List<CreateOrderItemInput> items, RuleConditions cond)
    {
        var maxCount = cond.MaxItemsPerOrder;
        var maxAmount = cond.MaxAmountPerOrder;
        var groups = new List<List<CreateOrderItemInput>>();
        var current = new List<CreateOrderItemInput>();
        decimal currentAmount = 0;

        foreach (var item in items)
        {
            var itemAmount = item.Quantity * item.UnitPrice;
            var exceedCount = maxCount.HasValue && current.Count >= maxCount.Value;
            var exceedAmount = maxAmount.HasValue && currentAmount + itemAmount > maxAmount.Value && current.Count > 0;
            if (current.Count > 0 && (exceedCount || exceedAmount))
            {
                groups.Add(current);
                current = new List<CreateOrderItemInput>();
                currentAmount = 0;
            }
            current.Add(item);
            currentAmount += itemAmount;
        }
        if (current.Count > 0) groups.Add(current);
        return groups.Count == 0 ? [items.ToList()] : groups;
    }

    private static bool MatchesSku(RuleConditions cond, IEnumerable<CreateOrderItemInput> items)
    {
        if (cond.SkuCodes == null || cond.SkuCodes.Count == 0) return true;
        var codes = items.Select(i => i.ChannelSkuCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return cond.SkuCodes.Any(c => codes.Contains(c));
    }

    private static bool MatchesAmount(RuleConditions cond, decimal amount)
    {
        if (cond.MinAmount.HasValue && amount < cond.MinAmount.Value) return false;
        if (cond.MaxAmount.HasValue && amount > cond.MaxAmount.Value) return false;
        return true;
    }

    private static RuleConditions ParseConditions(string json) =>
        SafeParse<RuleConditions>(json) ?? new RuleConditions();

    private static RuleActions ParseActions(string json) =>
        SafeParse<RuleActions>(json) ?? new RuleActions();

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

    private static string? Validate(OrderRuleInput input)
    {
        if (string.IsNullOrWhiteSpace(input.RuleName)) return "规则名称不能为空";
        if (!AllowedTypes.Contains(input.RuleType)) return "规则类型必须是 merge/split/presale/gift";
        try { NormalizeJson(input.ConditionsJson); NormalizeJson(input.ActionsJson); }
        catch (JsonException ex) { return ex.Message; }
        return null;
    }
}

public record OrderRuleInput(
    string RuleName,
    string RuleType,
    long? ShopId,
    long? ChannelId,
    int Priority,
    bool IsActive,
    string ConditionsJson,
    string ActionsJson);

public sealed record RuleConditions(
    bool SameCustomerAddress = false,
    int TimeWindowMinutes = 30,
    List<string>? SkuCodes = null,
    decimal? MinAmount = null,
    decimal? MaxAmount = null,
    int? MaxItemsPerOrder = null,
    decimal? MaxAmountPerOrder = null);

public sealed record RuleActions(
    string? GiftSkuCode = null,
    string? GiftProductName = null,
    string? GiftSpec = null,
    decimal GiftQuantity = 1);

public sealed record GiftSpec(string SkuCode, string ProductName, string? Spec, decimal Quantity, long RuleId);

public sealed record RuleDecision(
    OmsOrder? MergeTarget,
    List<List<CreateOrderItemInput>> ItemGroups,
    bool IsPresale,
    List<GiftSpec> Gifts,
    List<long> AppliedRuleIds);
