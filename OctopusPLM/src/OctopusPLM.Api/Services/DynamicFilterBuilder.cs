using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OctopusPLM.Api.Services;

public sealed class FlexibleStringConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number => JsonDocument.ParseValue(ref reader).RootElement.GetRawText(),
            JsonTokenType.Null => null,
            _ => throw new JsonException()
        };

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null) writer.WriteNullValue();
        else writer.WriteStringValue(value);
    }
}

public sealed class FilterRuleDto
{
    public string Field { get; set; } = string.Empty;
    public string Operator { get; set; } = string.Empty;
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? Value { get; set; }
    [JsonConverter(typeof(FlexibleStringConverter))]
    public string? ValueTo { get; set; }
}

public sealed class FilterGroupDto
{
    public string Logic { get; set; } = "AND";
    public List<FilterRuleDto> Rules { get; set; } = [];
}

public enum FilterValueKind
{
    String,
    Int,
    Long,
    Decimal,
    Date,
    /// <summary>由调用方提供表达式（如关联表解析后的 ID 集合）</summary>
    Custom
}

public sealed record FilterFieldSpec(
    string Field,
    FilterValueKind Kind,
    string? PropertyName = null,
    string[]? Operators = null,
    Func<ParameterExpression, FilterRuleDto, Expression?>? BuildCustom = null);

/// <summary>
/// PLM 列表自定义筛选通用构建器：白名单字段 + 白名单运算符 + 表达式树组合，
/// 不拼接 SQL；非法规则一律忽略，前后端空值/日期语义一致。
/// </summary>
public static class DynamicFilterBuilder
{
    public const int MaxRules = 20;
    private const int MaxValueLength = 128;

    private static readonly HashSet<string> AllowedOperators = new(StringComparer.OrdinalIgnoreCase)
    {
        "eq", "neq", "contains", "notContains", "gt", "gte", "lt", "lte", "between", "isEmpty", "isNotEmpty"
    };

    public static FilterGroupDto? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var group = JsonSerializer.Deserialize<FilterGroupDto>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
            if (group is null) return null;
            group.Logic = string.Equals(group.Logic, "OR", StringComparison.OrdinalIgnoreCase) ? "OR" : "AND";
            group.Rules = group.Rules is null ? [] : group.Rules.Take(MaxRules).ToList();
            return group;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static Expression<Func<T, bool>>? Build<T>(FilterGroupDto? group, IReadOnlyList<FilterFieldSpec> fields)
    {
        if (group is null || group.Rules.Count == 0) return null;

        var param = Expression.Parameter(typeof(T), "x");
        var byField = fields.ToDictionary(f => f.Field, StringComparer.OrdinalIgnoreCase);
        Expression? combined = null;

        foreach (var rule in group.Rules.Take(MaxRules))
        {
            var body = BuildRule(param, rule, byField);
            if (body is null) continue;
            combined = combined is null
                ? body
                : group.Logic == "OR" ? Expression.OrElse(combined, body) : Expression.AndAlso(combined, body);
        }

        return combined is null ? null : Expression.Lambda<Func<T, bool>>(combined, param);
    }

    private static Expression? BuildRule(
        ParameterExpression param, FilterRuleDto rule, Dictionary<string, FilterFieldSpec> byField)
    {
        if (string.IsNullOrWhiteSpace(rule.Field) || !AllowedOperators.Contains(rule.Operator)) return null;
        if (!byField.TryGetValue(rule.Field, out var spec)) return null;

        var op = rule.Operator.ToLowerInvariant();
        var allowedOps = spec.Operators is null ? AllowedOperators
            : new HashSet<string>(spec.Operators, StringComparer.OrdinalIgnoreCase);
        if (!allowedOps.Contains(op)) return null;

        var val = rule.Value?.Trim();
        var valTo = rule.ValueTo?.Trim();
        var isNullOp = op is "isempty" or "isnotempty";
        if (!isNullOp)
        {
            if (string.IsNullOrEmpty(val) || val.Length > MaxValueLength) return null;
            if (op == "between" && (string.IsNullOrEmpty(valTo) || valTo.Length > MaxValueLength)) return null;
        }

        if (spec.Kind == FilterValueKind.Custom)
            return spec.BuildCustom?.Invoke(param, rule);

        var prop = PropertyPath(param, spec.PropertyName ?? spec.Field);
        return spec.Kind switch
        {
            FilterValueKind.String => BuildStringRule(prop, op, val!),
            FilterValueKind.Int => BuildNumericRule<int>(prop, op, val!, valTo, int.TryParse, CultureInfo.InvariantCulture),
            FilterValueKind.Long => BuildNumericRule<long>(prop, op, val!, valTo, long.TryParse, CultureInfo.InvariantCulture),
            FilterValueKind.Decimal => BuildNumericRule<decimal>(prop, op, val!, valTo, decimal.TryParse, CultureInfo.InvariantCulture),
            FilterValueKind.Date => BuildDateRule(prop, op, val!, valTo),
            _ => null
        };
    }

    private static Expression BuildStringRule(MemberExpression prop, string op, string val)
    {
        var empty = Expression.Constant(string.Empty);
        var nullStr = Expression.Constant(null, typeof(string));
        switch (op)
        {
            case "isempty":
                return Expression.OrElse(Expression.Equal(prop, nullStr), Expression.Equal(prop, empty));
            case "isnotempty":
                return Expression.AndAlso(Expression.NotEqual(prop, nullStr), Expression.NotEqual(prop, empty));
            case "contains":
                return Expression.AndAlso(Expression.NotEqual(prop, nullStr),
                    Expression.Call(prop, typeof(string).GetMethod("Contains", [typeof(string)])!, Expression.Constant(val)));
            case "notcontains":
                return Expression.OrElse(Expression.Equal(prop, nullStr),
                    Expression.Not(Expression.Call(prop, typeof(string).GetMethod("Contains", [typeof(string)])!, Expression.Constant(val))));
            case "eq":
                return Expression.Equal(prop, Expression.Constant(val));
            case "neq":
                return Expression.NotEqual(prop, Expression.Constant(val));
            default:
                // 字符串字典序比较（EF Core 可翻译为 SQL 比较）
                var cmp = Expression.Call(typeof(string).GetMethod("Compare", [typeof(string), typeof(string)])!, prop, Expression.Constant(val));
                return op switch
                {
                    "gt" => Expression.GreaterThan(cmp, Expression.Constant(0)),
                    "gte" => Expression.GreaterThanOrEqual(cmp, Expression.Constant(0)),
                    "lt" => Expression.LessThan(cmp, Expression.Constant(0)),
                    "lte" => Expression.LessThanOrEqual(cmp, Expression.Constant(0)),
                    _ => Expression.Constant(true)
                };
        }
    }

    private static Expression BuildNumericRule<T>(
        MemberExpression prop, string op, string val, string? valTo,
        TryParse<T> tryParse, IFormatProvider provider) where T : struct, IComparable<T>
    {
        var underlying = Nullable.GetUnderlyingType(prop.Type);
        if (op is "isempty" or "isnotempty")
        {
            if (underlying is null)
                return Expression.Constant(op == "isnotempty");
            var isNull = Expression.Equal(prop, Expression.Constant(null, prop.Type));
            return op == "isempty" ? isNull : Expression.Not(isNull);
        }

        if (!tryParse(val, NumberStyles.Any, provider, out var number)) return Expression.Constant(false);
        T? numberTo = op == "between" && valTo is not null && tryParse(valTo, NumberStyles.Any, provider, out var n2) ? n2 : null;
        if (op == "between" && numberTo is null) return Expression.Constant(false);

        var nonNullProp = underlying is null ? (Expression)prop : Expression.Convert(prop, underlying);
        var lo = Expression.Constant(number);
        var hi = numberTo is null ? null : Expression.Constant(numberTo.Value);
        return op switch
        {
            "eq" => Expression.Equal(nonNullProp, lo),
            "neq" => Expression.NotEqual(nonNullProp, lo),
            "gt" => Expression.GreaterThan(nonNullProp, lo),
            "gte" => Expression.GreaterThanOrEqual(nonNullProp, lo),
            "lt" => Expression.LessThan(nonNullProp, lo),
            "lte" => Expression.LessThanOrEqual(nonNullProp, lo),
            "between" when hi is not null => Expression.AndAlso(
                Expression.GreaterThanOrEqual(nonNullProp, lo), Expression.LessThanOrEqual(nonNullProp, hi)),
            _ => Expression.Constant(true)
        };
    }

    private static Expression BuildDateRule(MemberExpression prop, string op, string val, string? valTo)
    {
        var underlying = Nullable.GetUnderlyingType(prop.Type);
        if (op is "isempty" or "isnotempty")
        {
            if (underlying is null)
                return Expression.Constant(op == "isnotempty");
            var isNull = Expression.Equal(prop, Expression.Constant(null, prop.Type));
            return op == "isempty" ? isNull : Expression.Not(isNull);
        }

        if (!DateTime.TryParse(val, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return Expression.Constant(false);
        var nonNullProp = underlying is null ? (Expression)prop : Expression.Convert(prop, underlying);
        if (op is "eq" or "neq")
        {
            // 日期按整天区间匹配，避免带时分秒的真实记录命不中
            var start = date.Date;
            var end = start.AddDays(1);
            var inDay = Expression.AndAlso(
                Expression.GreaterThanOrEqual(nonNullProp, Expression.Constant(start)),
                Expression.LessThan(nonNullProp, Expression.Constant(end)));
            return op == "neq" ? Expression.Not(inDay) : inDay;
        }

        if (op == "between")
        {
            if (!DateTime.TryParse(valTo, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d2))
                return Expression.Constant(false);
            return Expression.AndAlso(
                Expression.GreaterThanOrEqual(nonNullProp, Expression.Constant(date.Date)),
                Expression.LessThan(nonNullProp, Expression.Constant(d2.Date.AddDays(1))));
        }

        var cmp = Expression.Call(typeof(DateTime).GetMethod("Compare", [typeof(DateTime), typeof(DateTime)])!,
            nonNullProp, Expression.Constant(date.Date));
        return op switch
        {
            "gt" => Expression.GreaterThan(cmp, Expression.Constant(0)),
            "gte" => Expression.GreaterThanOrEqual(cmp, Expression.Constant(0)),
            "lt" => Expression.LessThan(cmp, Expression.Constant(0)),
            "lte" => Expression.LessThanOrEqual(cmp, Expression.Constant(0)),
            _ => Expression.Constant(true)
        };
    }

    private static MemberExpression PropertyPath(ParameterExpression param, string path)
    {
        Expression current = param;
        foreach (var part in path.Split('.'))
            current = Expression.Property(current, part);
        return (MemberExpression)current;
    }

    private delegate bool TryParse<T>(string s, NumberStyles style, IFormatProvider provider, out T result);
}
