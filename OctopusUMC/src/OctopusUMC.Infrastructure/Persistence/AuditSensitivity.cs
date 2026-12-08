using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace OctopusUMC.Infrastructure.Persistence;

/// <summary>审计留痕脱敏：query string / JSON body / 实体字段共用一套敏感键判定。</summary>
public static class AuditSensitivity
{
    public const string Masked = "***";
    public const int MaxBodyChars = 4000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly HashSet<string> SensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "oldpassword", "newpassword", "passwordhash",
        "token", "accesstoken", "refreshtoken",
        "secret", "clientsecret",
        "key", "apikey", "api_key", "authorization",
        "credential", "privatekey"
    };

    public static bool IsSensitive(string key) =>
        SensitiveKeys.Contains(key)
        || key.EndsWith("_password", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("_token", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("_secret", StringComparison.OrdinalIgnoreCase);

    public static object? MaskValue(string key, object? value) => IsSensitive(key) ? Masked : value;

    /// <summary>query string 脱敏（与网关 AuditLogService.MaskParams 同语义）</summary>
    public static string MaskQuery(string? query)
    {
        if (string.IsNullOrEmpty(query)) return string.Empty;
        var result = new StringBuilder();
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            var key = eq < 0 ? part : part[..eq];
            if (result.Length > 0) result.Append('&');
            result.Append(key).Append('=')
                  .Append(IsSensitive(key) ? Masked : (eq < 0 ? string.Empty : part[(eq + 1)..]));
        }
        return result.ToString();
    }

    /// <summary>JSON 请求体脱敏 + 截断。非法 JSON 按原文截断，不阻塞审计写入。</summary>
    public static string MaskBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var clone = JsonSerializer.Serialize(MaskElement(doc.RootElement), JsonOptions);
            return Truncate(clone);
        }
        catch (JsonException)
        {
            return Truncate(body);
        }
    }

    private static object? MaskElement(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject()
            .ToDictionary(p => p.Name, p => IsSensitive(p.Name) ? (object?)Masked : MaskElement(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Select(MaskElement).ToList(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDecimal(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null => null,
        _ => element.ToString()
    };

    public static string Truncate(string value) =>
        value.Length <= MaxBodyChars ? value : value[..MaxBodyChars] + "…[truncated]";
}
