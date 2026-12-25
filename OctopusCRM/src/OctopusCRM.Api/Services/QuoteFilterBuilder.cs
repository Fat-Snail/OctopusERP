using System.Linq.Expressions;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Services;

/// <summary>
/// 报价列表自定义筛选字段配置。通用解析/表达式组合由 DynamicFilterBuilder 提供。
/// </summary>
public static class QuoteFilterBuilder
{
    public const int MaxRules = DynamicFilterBuilder.MaxRules;

    private static readonly string[] LookupOps = ["eq", "neq", "contains", "notContains"];

    public static FilterGroupDto? Parse(string? json) => DynamicFilterBuilder.Parse(json);

    public static bool RequiresCustomerLookup(FilterGroupDto? group) =>
        group?.Rules.Any(r => string.Equals(r.Field, "customerName", StringComparison.OrdinalIgnoreCase)) == true;

    public static bool RequiresInquiryLookup(FilterGroupDto? group) =>
        group?.Rules.Any(r => string.Equals(r.Field, "inquiryCode", StringComparison.OrdinalIgnoreCase)) == true;

    public static Expression<Func<CrmQuote, bool>>? Build(
        FilterGroupDto? group,
        IReadOnlyCollection<long>? customerIds = null,
        IReadOnlyCollection<long>? inquiryIds = null)
    {
        var specs = new List<FilterFieldSpec>
        {
            new("quoteCode", FilterValueKind.String),
            new("status", FilterValueKind.String),
            new("approvalStatus", FilterValueKind.String),
            new("currency", FilterValueKind.String),
            new("revisionNo", FilterValueKind.Int),
            new("totalAmount", FilterValueKind.Decimal),
            new("createdAt", FilterValueKind.Date),
            new("customerName", FilterValueKind.Custom, Operators: LookupOps,
                BuildCustom: (p, r) => BuildLookup(p, r, nameof(CrmQuote.CustomerId), customerIds ?? [])),
            new("inquiryCode", FilterValueKind.Custom, Operators: LookupOps,
                BuildCustom: (p, r) => BuildLookup(p, r, nameof(CrmQuote.InquiryId), inquiryIds ?? [])),
        };
        return DynamicFilterBuilder.Build<CrmQuote>(group, specs);
    }

    private static Expression? BuildLookup(
        ParameterExpression param, FilterRuleDto rule, string propertyName, IReadOnlyCollection<long> ids)
    {
        var op = rule.Operator.ToLowerInvariant();
        var contains = Expression.Call(
            typeof(Enumerable), nameof(Enumerable.Contains), [typeof(long)],
            Expression.Constant(ids, typeof(IEnumerable<long>)), Expression.Property(param, propertyName));
        return op == "neq" || op == "notcontains" ? Expression.Not(contains) : contains;
    }
}
