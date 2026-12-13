using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

/// <summary>CB-19 选仓结果：选中仓 + 规则命中 + 候选仓打分明细。</summary>
public record FulfillmentRouteResult(
    long? WarehouseId, string? WarehouseName, string Result,
    long? RuleId, string? RuleName, List<FulfillmentCandidate> Candidates, string? Reason);

public record FulfillmentCandidate(
    long WarehouseId, string WarehouseName, string WarehouseType, string CountryCode,
    decimal AvailableQty, int LeadTimeDays, decimal ShippingCost, decimal TaxRate,
    decimal Score, string? RejectReason);

/// <summary>
/// CB-19 履约路由：按目的国匹配启用规则（优先级降序），对候选仓按可售库存过滤后，
/// 用「时效 / 运费 / 税费」加权打分选最优仓；全程留审计（规则命中、候选仓、落选原因）。
/// 无候选仓时返回明确结果（no_candidate）而非静默下单。
/// </summary>
public class FulfillmentRouteService(WmsDbContext db)
{
    public async Task<FulfillmentRouteResult> RouteAsync(
        string orderNo, string destinationCountry, decimal requiredQty, long operatorId = 1)
    {
        var country = (destinationCountry ?? "").Trim().ToUpperInvariant();
        var now = DateTime.UtcNow;

        // 命中规则：目的国精确匹配优先，其次通配 *；同优先级按 RuleId 稳定排序。
        var rule = await db.FulfillmentRules
            .Where(r => r.IsActive == "1" && (r.DestinationCountry == country || r.DestinationCountry == "*"))
            .OrderByDescending(r => r.DestinationCountry == country ? 1 : 0)
            .ThenByDescending(r => r.Priority)
            .ThenBy(r => r.RuleId)
            .FirstOrDefaultAsync();

        if (rule == null)
        {
            var result = new FulfillmentRouteResult(null, null, "no_rule", null, null, new(), "无启用的履约路由规则");
            await AuditAsync(orderNo, country, result, operatorId, now);
            return result;
        }

        // 候选仓：仓型匹配规则；库存属性按目的国选（US 走 duty_paid，其他走 bonded/duty_paid 均可）。
        var warehouses = await db.Warehouses
            .Where(w => w.Status == "active" && (rule.WarehouseType == "*" || w.WarehouseType == rule.WarehouseType))
            .ToListAsync();

        var candidates = new List<FulfillmentCandidate>();
        foreach (var wh in warehouses)
        {
            var available = await db.Inventories
                .Where(inv => inv.WarehouseId == wh.WarehouseId)
                .SumAsync(inv => inv.Quantity - inv.LockedQuantity);

            // 阶段 0.3：三个指标统一按「仓型 × 目的国」取值；规则覆盖值优先，未配置走兜底。
            var whType = wh.WarehouseType ?? WarehouseTypes.Domestic;
            var lead = rule.LeadTimeDaysOverride ?? FulfillmentDefaults.LeadTimeDays(whType, country);
            var cost = rule.ShippingCostOverride ?? FulfillmentDefaults.ShippingCost(whType, country);
            var tax = rule.TaxRateOverride ?? FulfillmentDefaults.TaxRate(whType, country);

            if (available < Math.Max(requiredQty, rule.MinAvailableQty))
            {
                candidates.Add(new FulfillmentCandidate(wh.WarehouseId, wh.WarehouseName,
                    whType, wh.CountryCode ?? "", available,
                    lead, cost, tax,
                    0, $"可售库存 {available} 低于需求 {Math.Max(requiredQty, rule.MinAvailableQty)}"));
                continue;
            }

            // 打分：时效/运费/税费归一化后加权，越高越优。
            var score = rule.WeightLeadTime * (100 - Math.Min(lead, 30)) / 30m
                      + rule.WeightShippingCost * (100 - Math.Min(cost, 100)) / 100m
                      + rule.WeightTax * (100 - Math.Min(tax, 100)) / 100m;
            candidates.Add(new FulfillmentCandidate(wh.WarehouseId, wh.WarehouseName,
                whType, wh.CountryCode ?? "", available, lead, cost, tax,
                Math.Round(score, 2), null));
        }

        var selected = candidates.Where(c => c.RejectReason == null)
            .OrderByDescending(c => c.Score).ThenBy(c => c.WarehouseId).FirstOrDefault();

        var routeResult = selected == null
            ? new FulfillmentRouteResult(null, null, "no_candidate", rule.RuleId, rule.RuleName,
                candidates, "无满足可售库存与仓型的候选仓")
            : new FulfillmentRouteResult(selected.WarehouseId, selected.WarehouseName, "matched",
                rule.RuleId, rule.RuleName, candidates, null);

        await AuditAsync(orderNo, country, routeResult, operatorId, now);
        return routeResult;
    }

    /// <summary>规则变更留审计（新增/更新/启停），SnapshotJson 记录规则快照。</summary>
    public async Task AuditRuleChangeAsync(WmsFulfillmentRule rule, string action, long operatorId = 1)
    {
        db.FulfillmentAudits.Add(new WmsFulfillmentAudit
        {
            OrderNo = $"RULE-{rule.RuleId}",
            DestinationCountry = rule.DestinationCountry,
            RuleId = rule.RuleId > 0 ? rule.RuleId : null,
            RuleName = rule.RuleName,
            CandidatesJson = JsonSerializer.Serialize(new[] { rule }),
            Result = action,
            Reason = $"规则变更：{action}",
            OperatorId = operatorId,
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task AuditAsync(string orderNo, string country, FulfillmentRouteResult result, long operatorId, DateTime now)
    {
        db.FulfillmentAudits.Add(new WmsFulfillmentAudit
        {
            OrderNo = orderNo,
            DestinationCountry = country,
            RuleId = result.RuleId,
            RuleName = result.RuleName,
            SelectedWarehouseId = result.WarehouseId,
            SelectedWarehouseName = result.WarehouseName,
            CandidatesJson = JsonSerializer.Serialize(result.Candidates),
            Result = result.Result,
            Reason = result.Reason,
            OperatorId = operatorId,
            CreatedAt = now,
        });
        await db.SaveChangesAsync();
    }
}
