namespace OctopusWMS.Api.Services;

/// <summary>
/// 仓类型常量与校验，对齐 <see cref="StockTypes"/> 的做法。
/// 新增仓型只需在此加常量 + 白名单，不改业务流程代码。
/// forward（前置仓）/ line_side（线边仓）为架构方案 docs/architecture/WMS_GENERAL_WAREHOUSE_ARCHITECTURE.md
/// 规划中的仓型，提前登记以便流程侧统一按仓类型识别。
/// </summary>
public static class WarehouseTypes
{
    public const string Domestic = "domestic";
    public const string Bonded = "bonded";
    public const string Overseas = "overseas";
    public const string Fba = "fba";
    public const string ThirdParty = "3pl";
    /// <summary>前置仓（规划仓型）。</summary>
    public const string Forward = "forward";
    /// <summary>线边仓（规划仓型）。</summary>
    public const string LineSide = "line_side";

    /// <summary>履约规则通配标记（WmsFulfillmentRule.WarehouseType="*"），不是真实仓型，不进白名单。</summary>
    public const string Any = "*";

    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
        { Domestic, Bonded, Overseas, Fba, ThirdParty, Forward, LineSide };

    public static string Normalize(string? type) =>
        string.IsNullOrWhiteSpace(type) ? Domestic : type.Trim().ToLowerInvariant();

    public static bool IsValid(string? type) => All.Contains(Normalize(type));
}
