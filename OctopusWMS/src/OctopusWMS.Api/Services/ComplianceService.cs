using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public record ComplianceCheckRequest(long PlmProductId, string? DestinationCountry);
public record ComplianceViolation(string Code, string Message, string Severity);
public record ComplianceResult(bool Allowed, IReadOnlyList<ComplianceViolation> Violations);

public record UpsertComplianceRuleRequest(
    string RuleCode, string RuleType, string? Keyword, string? DestinationCountry,
    string Action, string Message, string? IsActive = "1");

/// <summary>
/// CB-26 申报要素与禁限运校验：下单/出库前检查 HS、申报名、价值、原产地完整性，
/// 并按目的国命禁运规则（电池/液体/粉末/品牌侵权）。
/// </summary>
public class ComplianceService(WmsDbContext db)
{
    public static readonly string[] RuleTypes = ["battery", "liquid", "powder", "brand", "origin"];

    public async Task<object> GetRulesAsync()
    {
        var rows = await db.ComplianceRules.OrderBy(x => x.RuleId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsComplianceRule? Rule, string? Error)> UpsertAsync(UpsertComplianceRuleRequest req)
    {
        var type = (req.RuleType ?? "").Trim().ToLowerInvariant();
        if (!RuleTypes.Contains(type)) return (null, $"规则类型必须是 {string.Join("/", RuleTypes)}");
        var action = (req.Action ?? "").Trim().ToLowerInvariant();
        if (action is not ("block" or "warn")) return (null, "动作只能是 block / warn");
        var code = (req.RuleCode ?? "").Trim();
        if (string.IsNullOrWhiteSpace(code)) return (null, "规则编码不能为空");
        var rule = await db.ComplianceRules.FirstOrDefaultAsync(x => x.RuleCode == code);
        if (rule is null)
        {
            rule = new WmsComplianceRule { RuleCode = code, CreatedAt = DateTime.UtcNow };
            db.ComplianceRules.Add(rule);
        }
        rule.RuleType = type;
        rule.Keyword = req.Keyword;
        rule.DestinationCountry = string.IsNullOrWhiteSpace(req.DestinationCountry)
            ? null : req.DestinationCountry.Trim().ToUpperInvariant();
        rule.Action = action;
        rule.Message = req.Message;
        rule.IsActive = req.IsActive ?? "1";
        await db.SaveChangesAsync();
        return (rule, null);
    }

    public async Task<ComplianceResult> ValidateAsync(ComplianceCheckRequest req)
    {
        var violations = new List<ComplianceViolation>();
        var profile = await db.CustomsProducts.FirstOrDefaultAsync(x => x.PlmProductId == req.PlmProductId);
        if (profile is null)
            return new ComplianceResult(false, [new ComplianceViolation("NO_PROFILE", "商品未建立跨境档案", "block")]);

        if (string.IsNullOrWhiteSpace(profile.HsCode))
            violations.Add(new ComplianceViolation("HS_MISSING", "缺少 HS Code", "block"));
        if (string.IsNullOrWhiteSpace(profile.DeclareNameEn))
            violations.Add(new ComplianceViolation("DECLARE_NAME_MISSING", "缺少英文申报名", "block"));
        if (profile.DeclareValue <= 0)
            violations.Add(new ComplianceViolation("DECLARE_VALUE_INVALID", "申报价值必须大于 0", "block"));
        if (string.IsNullOrWhiteSpace(profile.OriginCountry))
            violations.Add(new ComplianceViolation("ORIGIN_MISSING", "缺少原产地", "block"));

        var country = (req.DestinationCountry ?? "").Trim().ToUpperInvariant();
        var rules = await db.ComplianceRules.Where(x => x.IsActive == "1"
            && (x.DestinationCountry == null || x.DestinationCountry == country)).ToListAsync();
        var haystack = $"{profile.ProductName} {profile.Material} {profile.Usage} {profile.DeclareNameEn}";
        foreach (var rule in rules)
        {
            var hit = rule.RuleType switch
            {
                "battery" => profile.BatteryFlag,
                "liquid" => haystack.Contains("liquid", StringComparison.OrdinalIgnoreCase)
                    || haystack.Contains("液体", StringComparison.Ordinal),
                "powder" => haystack.Contains("powder", StringComparison.OrdinalIgnoreCase)
                    || haystack.Contains("粉末", StringComparison.Ordinal),
                "brand" or "origin" => !string.IsNullOrWhiteSpace(rule.Keyword)
                    && haystack.Contains(rule.Keyword, StringComparison.OrdinalIgnoreCase),
                _ => false,
            };
            if (hit)
                violations.Add(new ComplianceViolation(rule.RuleCode, rule.Message, rule.Action));
        }
        return new ComplianceResult(!violations.Any(x => x.Severity == "block"), violations);
    }
}
