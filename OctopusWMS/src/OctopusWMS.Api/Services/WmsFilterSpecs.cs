using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;

namespace OctopusWMS.Api.Services;

/// <summary>
/// WMS 列表自定义筛选通用白名单：由实体标量属性反射生成 FilterFieldSpec（进程内缓存），
/// 复用 DynamicFilterBuilder 的表达式树与运算符白名单，不拼接 SQL。
/// </summary>
public static class WmsFilterSpecs
{
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<FilterFieldSpec>> Cache = new();

    public static IReadOnlyList<FilterFieldSpec> SpecsFor<T>() => Cache.GetOrAdd(typeof(T), static t =>
    {
        var specs = new List<FilterFieldSpec>();
        foreach (var prop in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0) continue;
            var kind = Classify(prop.PropertyType);
            if (kind is null) continue;
            var field = char.ToLowerInvariant(prop.Name[0]) + prop.Name[1..];
            specs.Add(new FilterFieldSpec(field, kind.Value, prop.Name));
        }
        return specs;
    });

    public static IQueryable<T> Apply<T>(IQueryable<T> query, string? rules)
    {
        var expr = DynamicFilterBuilder.Build<T>(DynamicFilterBuilder.Parse(rules), SpecsFor<T>());
        return expr is null ? query : query.Where(expr);
    }

    private static FilterValueKind? Classify(Type type)
    {
        var u = Nullable.GetUnderlyingType(type) ?? type;
        if (u == typeof(string)) return FilterValueKind.String;
        if (u == typeof(int)) return FilterValueKind.Int;
        if (u == typeof(long)) return FilterValueKind.Long;
        if (u == typeof(decimal)) return FilterValueKind.Decimal;
        if (u == typeof(DateTime)) return FilterValueKind.Date;
        return null;
    }
}
