using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>
/// FR-08 风控引擎：买家/电话/地址黑名单拦截，高频/大额/异地异常规则检测。
/// 命中黑名单直接拦截；命中规则按动作 block（拦截）或 review（转人工复核队列）。
/// </summary>
public class RiskService(OmsDbContext db)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private static readonly string[] AllowedTypes = ["high_frequency", "large_amount", "cross_region"];
    private static readonly string[] AllowedActions = ["block", "review"];
    private static readonly string[] AllowedMatchTypes = ["buyer", "phone", "address"];

    // ── 黑名单 CRUD ───────────────────────────────────────────────────

    public async Task<List<OmsRiskBlacklist>> ListBlacklistAsync(string? matchType = null)
    {
        var q = db.RiskBlacklists.AsQueryable();
        if (!string.IsNullOrEmpty(matchType)) q = q.Where(x => x.MatchType == matchType);
        return await q.OrderByDescending(x => x.CreatedAt).ToListAsync();
    }

    public async Task<(OmsRiskBlacklist? row, string? error)> AddBlacklistAsync(
        string matchType, string matchValue, string? reason, DateTime? expiresAt, string? createdBy)
    {
        matchType = (matchType ?? "").Trim().ToLowerInvariant();
        if (!AllowedMatchTypes.Contains(matchType)) return (null, "匹配类型必须是 buyer/phone/address");
        if (string.IsNullOrWhiteSpace(matchValue)) return (null, "匹配值不能为空");
        if (await db.RiskBlacklists.AnyAsync(x => x.MatchType == matchType && x.MatchValue == matchValue.Trim()))
            return (null, "该黑名单项已存在");

        var row = new OmsRiskBlacklist
        {
            MatchType = matchType, MatchValue = matchValue.Trim(), Reason = reason,
            ExpiresAt = expiresAt, IsActive = true, CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow,
        };
        db.RiskBlacklists.Add(row);
        await db.SaveChangesAsync();
        return (row, null);
    }

    public async Task<bool> RemoveBlacklistAsync(long id)
    {
        var row = await db.RiskBlacklists.FindAsync(id);
        if (row == null) return false;
        db.RiskBlacklists.Remove(row);
        await db.SaveChangesAsync();
        return true;
    }

    // ── 规则 CRUD ─────────────────────────────────────────────────────

    public async Task<List<OmsRiskRule>> ListRulesAsync(string? ruleType = null, bool? isActive = null)
    {
        var q = db.RiskRules.AsQueryable();
        if (!string.IsNullOrEmpty(ruleType)) q = q.Where(x => x.RuleType == ruleType);
        if (isActive.HasValue) q = q.Where(x => x.IsActive == isActive.Value);
        return await q.OrderByDescending(x => x.Priority).ThenBy(x => x.RuleId).ToListAsync();
    }

    public async Task<(OmsRiskRule? rule, string? error)> CreateRuleAsync(RiskRuleInput input)
    {
        var error = ValidateRule(input);
        if (error != null) return (null, error);
        var now = DateTime.UtcNow;
        var rule = new OmsRiskRule
        {
            RuleName = input.RuleName.Trim(), RuleType = input.RuleType.Trim(),
            ShopId = input.ShopId, Priority = input.Priority, IsActive = input.IsActive,
            Action = input.Action.Trim(), ConditionsJson = NormalizeJson(input.ConditionsJson),
            CreatedAt = now, UpdatedAt = now,
        };
        db.RiskRules.Add(rule);
        await db.SaveChangesAsync();
        return (rule, null);
    }

    public async Task<(OmsRiskRule? rule, string? error)> UpdateRuleAsync(long id, RiskRuleInput input)
    {
        var rule = await db.RiskRules.FindAsync(id);
        if (rule == null) return (null, "规则不存在");
        var error = ValidateRule(input);
        if (error != null) return (null, error);
        rule.RuleName = input.RuleName.Trim();
        rule.RuleType = input.RuleType.Trim();
        rule.ShopId = input.ShopId;
        rule.Priority = input.Priority;
        rule.IsActive = input.IsActive;
        rule.Action = input.Action.Trim();
        rule.ConditionsJson = NormalizeJson(input.ConditionsJson);
        rule.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (rule, null);
    }

    public async Task<bool> DeleteRuleAsync(long id)
    {
        var rule = await db.RiskRules.FindAsync(id);
        if (rule == null) return false;
        db.RiskRules.Remove(rule);
        await db.SaveChangesAsync();
        return true;
    }

    // ── 复核队列 ──────────────────────────────────────────────────────

    public async Task<List<OmsRiskReview>> ListReviewsAsync(string? status = null)
    {
        var q = db.RiskReviews.AsQueryable();
        if (!string.IsNullOrEmpty(status)) q = q.Where(x => x.Status == status);
        return await q.OrderByDescending(x => x.CreatedAt).Take(200).ToListAsync();
    }

    public async Task<(OmsRiskReview? row, string? error)> ReviewAsync(
        long id, bool approve, string? operatorName, string? note)
    {
        var row = await db.RiskReviews.FindAsync(id);
        if (row == null) return (null, "复核单不存在");
        if (row.Status != "pending") return (null, $"状态 {row.Status} 不能复核");

        row.Status = approve ? "approved" : "rejected";
        row.Operator = operatorName ?? "system";
        row.OperatorNote = note;
        row.ReviewedAt = DateTime.UtcNow;

        var order = await db.Orders.FindAsync(row.OrderId);
        if (order != null && order.Status == "risk_hold")
        {
            if (approve)
            {
                // 复核通过：回到正常待处理状态（预售仍保持 presale 由 FR-04 规则决定）
                order.Status = "created";
            }
            else
            {
                order.Status = "cancelled";
                order.Remark = AppendRemark(order.Remark, $"风控驳回:{note}");
            }
            order.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
        return (row, null);
    }

    // ── 风控评估 ──────────────────────────────────────────────────────

    public async Task<RiskDecision> EvaluateAsync(long shopId, CreateOrderInput input, decimal totalAmount)
    {
        var now = DateTime.UtcNow;
        var buyer = input.CustomerName ?? "未知";
        var phone = input.CustomerPhone ?? "";
        var address = input.ShipAddress ?? "";

        // 1) 黑名单（精确值 + 包含匹配，地址用关键词包含）
        var blacklist = await db.RiskBlacklists
            .Where(x => x.IsActive && (!x.ExpiresAt.HasValue || x.ExpiresAt > now))
            .ToListAsync();
        foreach (var b in blacklist)
        {
            var value = b.MatchValue ?? "";
            var hit = b.MatchType switch
            {
                "buyer" => buyer.Equals(value, StringComparison.OrdinalIgnoreCase),
                "phone" => !string.IsNullOrEmpty(phone) && phone.Contains(value),
                "address" => !string.IsNullOrEmpty(address) && address.Contains(value),
                _ => false,
            };
            if (hit) return RiskDecision.Block($"命中{b.MatchType}黑名单：{value}", $"blacklist:{b.BlacklistId}");
        }

        // 2) 规则
        var rules = await db.RiskRules
            .Where(r => r.IsActive && (r.ShopId == null || r.ShopId == shopId))
            .OrderByDescending(r => r.Priority).ThenBy(r => r.RuleId)
            .ToListAsync();
        foreach (var rule in rules)
        {
            var cond = ParseConditions(rule.ConditionsJson);
            var hit = rule.RuleType switch
            {
                "high_frequency" => await IsHighFrequencyAsync(buyer, phone, cond.WindowMinutes, cond.MaxOrders, now),
                "large_amount" => totalAmount >= cond.MaxAmount,
                "cross_region" => IsCrossRegion(address, cond.AllowedRegions),
                _ => false,
            };
            if (!hit) continue;
            var reason = $"命中风控规则：{rule.RuleName}";
            return rule.Action == "block"
                ? RiskDecision.Block(reason, $"rule:{rule.RuleId}")
                : RiskDecision.NeedReview(reason, $"rule:{rule.RuleId}");
        }

        return RiskDecision.Pass();
    }

    private async Task<bool> IsHighFrequencyAsync(string buyer, string phone, int windowMinutes, int maxOrders, DateTime now)
    {
        if (maxOrders <= 0) return false;
        var since = now.AddMinutes(-Math.Max(1, windowMinutes));
        return await db.Orders.CountAsync(o =>
            o.CustomerName == buyer && o.CustomerPhone == phone && o.OrderDate >= since) >= maxOrders;
    }

    private static bool IsCrossRegion(string address, List<string>? allowedRegions)
    {
        if (allowedRegions == null || allowedRegions.Count == 0) return false;
        return !allowedRegions.Any(r => !string.IsNullOrWhiteSpace(r) && address.Contains(r));
    }

    private static RiskConditions ParseConditions(string json)
    {
        try { return JsonSerializer.Deserialize<RiskConditions>(json, JsonOpts) ?? new RiskConditions(); }
        catch { return new RiskConditions(); }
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
        catch { throw new JsonException("ConditionsJson 必须是 JSON 对象"); }
    }

    private static string? ValidateRule(RiskRuleInput input)
    {
        if (string.IsNullOrWhiteSpace(input.RuleName)) return "规则名称不能为空";
        if (!AllowedTypes.Contains(input.RuleType)) return "规则类型必须是 high_frequency/large_amount/cross_region";
        if (!AllowedActions.Contains(input.Action)) return "动作必须是 block/review";
        try { NormalizeJson(input.ConditionsJson); } catch (JsonException ex) { return ex.Message; }
        return null;
    }

    private static string AppendRemark(string? old, string add) =>
        string.IsNullOrWhiteSpace(old) ? add : $"{old} | {add}";
}

public record RiskRuleInput(
    string RuleName, string RuleType, long? ShopId, int Priority, bool IsActive, string Action, string ConditionsJson);

public sealed record RiskConditions(
    int WindowMinutes = 60,
    int MaxOrders = 5,
    decimal MaxAmount = 100000,
    List<string>? AllowedRegions = null);

public sealed record RiskDecision(bool Blocked, string Reason, string Source, bool NeedsReview)
{
    public static RiskDecision Pass() => new(false, "", "", false);
    public static RiskDecision Block(string reason, string source) => new(true, reason, source, false);
    public static RiskDecision NeedReview(string reason, string source) => new(false, reason, source, true);
}
