using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Services;

/// <summary>
/// CRM 各列表页自定义筛选字段白名单。字段键与前端 FilterField.key 一一对应，
/// 任何未在此声明的字段或运算符都会被 DynamicFilterBuilder 忽略。
/// </summary>
public static class CrmFilterSpecs
{
    private static readonly string[] TextOps = ["eq", "neq", "contains", "notContains", "isEmpty", "isNotEmpty"];
    private static readonly string[] LookupOps = ["eq", "neq", "contains", "notContains"];

    public static IReadOnlyList<FilterFieldSpec> Customers() =>
    [
        new("customerCode", FilterValueKind.String, Operators: TextOps),
        new("customerName", FilterValueKind.String, Operators: TextOps),
        new("customerType", FilterValueKind.String),
        new("sourceChannel", FilterValueKind.String),
        new("businessModel", FilterValueKind.String),
        new("level", FilterValueKind.String),
        new("status", FilterValueKind.String),
        new("ownershipType", FilterValueKind.String),
        new("lifecycleStage", FilterValueKind.String),
        new("creditStatus", FilterValueKind.String),
        new("creditLimit", FilterValueKind.Decimal),
        new("ownerUserId", FilterValueKind.Long),
        new("createdAt", FilterValueKind.Date),
        new("protectionUntil", FilterValueKind.Date),
        new("lastFollowUpAt", FilterValueKind.Date),
    ];

    public static IReadOnlyList<FilterFieldSpec> Leads() =>
    [
        new("leadCode", FilterValueKind.String, Operators: TextOps),
        new("leadName", FilterValueKind.String, Operators: TextOps),
        new("sourceChannel", FilterValueKind.String),
        new("businessModel", FilterValueKind.String),
        new("stage", FilterValueKind.String),
        new("intentLevel", FilterValueKind.String),
        new("contactName", FilterValueKind.String, Operators: TextOps),
        new("phone", FilterValueKind.String, Operators: TextOps),
        new("createdAt", FilterValueKind.Date),
        new("updatedAt", FilterValueKind.Date),
    ];

    public static IReadOnlyList<FilterFieldSpec> Inquiries(CrmDbContext db) =>
    [
        new("inquiryCode", FilterValueKind.String, Operators: TextOps),
        new("title", FilterValueKind.String, Operators: TextOps),
        new("status", FilterValueKind.String),
        new("assignedToName", FilterValueKind.String, Operators: TextOps),
        new("expectedDelivery", FilterValueKind.Date),
        new("createdAt", FilterValueKind.Date),
        new("customerName", FilterValueKind.Custom, Operators: LookupOps,
            BuildCustom: (p, r) => BuildCustomerNameLookup(db, p, r, nameof(CrmInquiry.CustomerId))),
    ];

    public static IReadOnlyList<FilterFieldSpec> Contracts(CrmDbContext db) =>
    [
        new("contractCode", FilterValueKind.String, Operators: TextOps),
        new("title", FilterValueKind.String, Operators: TextOps),
        new("status", FilterValueKind.String),
        new("currency", FilterValueKind.String),
        new("totalAmount", FilterValueKind.Decimal),
        new("season", FilterValueKind.String),
        new("customerOrderNo", FilterValueKind.String, Operators: TextOps),
        new("deliveryDate", FilterValueKind.Date),
        new("signDate", FilterValueKind.Date),
        new("createdAt", FilterValueKind.Date),
        new("customerName", FilterValueKind.Custom, Operators: LookupOps,
            BuildCustom: (p, r) => BuildCustomerNameLookup(db, p, r, nameof(CrmContract.CustomerId))),
    ];

    public static IReadOnlyList<FilterFieldSpec> FollowUpReminders() =>
    [
        new("reminderCode", FilterValueKind.String, Operators: TextOps),
        new("skuCode", FilterValueKind.String, Operators: TextOps),
        new("dayOfMonth", FilterValueKind.Int),
        new("action", FilterValueKind.String, Operators: TextOps),
        new("assignedToName", FilterValueKind.String, Operators: TextOps),
        new("status", FilterValueKind.String),
        new("lastDoneMonth", FilterValueKind.String),
        new("remark", FilterValueKind.String, Operators: TextOps),
        new("createdAt", FilterValueKind.Date),
    ];

    /// <summary>跟进日志列表筛选用的投影对（F=跟进记录，C=关联客户）。</summary>
    public sealed class FollowUpLogRow
    {
        public CrmCustomerFollowUp F { get; set; } = null!;
        public CrmCustomer? C { get; set; }
    }

    public static IReadOnlyList<FilterFieldSpec> FollowUpLogs() =>
    [
        new("content", FilterValueKind.String, "F.Content", TextOps),
        new("nextAction", FilterValueKind.String, "F.NextAction", TextOps),
        new("channel", FilterValueKind.String, "F.Channel"),
        new("source", FilterValueKind.String, "F.Source"),
        new("createdByName", FilterValueKind.String, "F.CreatedByName", TextOps),
        new("contactedAt", FilterValueKind.Date, "F.ContactedAt"),
        new("customerCode", FilterValueKind.String, "C.CustomerCode", TextOps),
        new("customerName", FilterValueKind.String, "C.CustomerName", TextOps),
        new("ownerUserId", FilterValueKind.Long, "C.OwnerUserId"),
    ];

    /// <summary>
    /// 关联客户名解析为 CustomerId 集合：在表达式树构建阶段查客户表取值，
    /// 不拼接 SQL；列表本身的权限/行级范围过滤仍由各服务前置条件保证。
    /// </summary>
    private static Expression BuildCustomerNameLookup(
        CrmDbContext db, ParameterExpression param, FilterRuleDto rule, string customerIdProperty)
    {
        var op = rule.Operator.ToLowerInvariant();
        var val = (rule.Value ?? string.Empty).Trim();
        var baseQuery = db.Customers.AsNoTracking().AsQueryable();
        List<long> ids = op switch
        {
            "eq" => baseQuery.Where(c => c.CustomerName == val).Select(c => c.CustomerId).ToList(),
            "neq" => baseQuery.Where(c => c.CustomerName != val).Select(c => c.CustomerId).ToList(),
            "contains" => baseQuery.Where(c => c.CustomerName.Contains(val)).Select(c => c.CustomerId).ToList(),
            "notcontains" => baseQuery.Where(c => !c.CustomerName.Contains(val)).Select(c => c.CustomerId).ToList(),
            _ => []
        };
        return Expression.Call(
            typeof(Enumerable), nameof(Enumerable.Contains), [typeof(long)],
            Expression.Constant(ids, typeof(IEnumerable<long>)), Expression.Property(param, customerIdProperty));
    }
}
