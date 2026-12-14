using System.Collections.Frozen;

namespace OctopusWMS.Api.Services;

/// <summary>
/// 承载库存属性的实体统一契约（阶段 3）。SaveChanges 据此集中派生双维度，
/// 覆盖所有写入点而不逐个改服务。当前仅 WmsInventory（分账核心）实现；
/// 其余单据实体的 StockType 是属性快照，3.2/3.3 逐点铺开时再实现。
/// </summary>
public interface IStockTyped
{
    string StockType { get; set; }
    string StockStatus { get; set; }
    string CustomsStatus { get; set; }
}

/// <summary>
/// 质量/可用状态维度（阶段 3 正交化）。与海关监管状态正交：
/// 通用仓储语义，非跨境仓同样有 inspect / defect / return / in_production。
/// </summary>
public static class StockStatuses
{
    public const string Available = "available";
    public const string Inspect = "inspect";
    public const string Defect = "defect";
    public const string Return = "return";
    /// <summary>线边仓在制状态（D2 本期纳入）。</summary>
    public const string InProduction = "in_production";

    public static readonly FrozenSet<string> All = new[]
    {
        Available, Inspect, Defect, Return, InProduction
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static string Normalize(string? status) =>
        string.IsNullOrWhiteSpace(status) ? Available : status.Trim().ToLowerInvariant();

    public static bool IsValid(string? status) => All.Contains(Normalize(status));
}

/// <summary>
/// 海关监管状态维度（阶段 3 正交化）。与质量状态正交：
/// 跨境语义，非跨境仓恒为 none。
/// </summary>
public static class CustomsStatuses
{
    public const string DutyPaid = "duty_paid";
    public const string Bonded = "bonded";
    /// <summary>非跨境 / 无海关监管归属。</summary>
    public const string None = "none";

    public static readonly FrozenSet<string> All = new[]
    {
        DutyPaid, Bonded, None
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static string Normalize(string? status) =>
        string.IsNullOrWhiteSpace(status) ? None : status.Trim().ToLowerInvariant();

    public static bool IsValid(string? status) => All.Contains(Normalize(status));

    /// <summary>
    /// 保税类海关监管方式。仓库 CustomsRegime 命中这些值时，
    /// 存量质量类库存（无监管信息）的 CustomsStatus 推断为 bonded（D3）。
    /// 1210 = 保税跨境电商（网购保税进口）；9610/9710/9810 均为非保税出口模式。
    /// </summary>
    public static readonly FrozenSet<string> BondedRegimes =
        new[] { "1210" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsBondedRegime(string? regime) =>
        !string.IsNullOrWhiteSpace(regime) && BondedRegimes.Contains(regime.Trim());
}

/// <summary>
/// 旧单值 StockType ↔ 双维度（StockStatus + CustomsStatus）的映射。
/// 阶段 3.0 纯函数、零副作用；3.1 用它做 SaveChanges 派生与存量回填。
/// </summary>
public static class StockDimensionMapper
{
    /// <summary>
    /// 单值 → 双维度。质量类存量（inspect/defect/return）本身不含监管信息：
    /// 传 customsRegime 时按 D3 口径推断（保税仓→bonded，否则→none）；
    /// 不传则一律 none（不臆造监管归属）。
    /// </summary>
    public static (string StockStatus, string CustomsStatus) FromStockType(
        string? stockType, string? customsRegime = null)
    {
        var type = StockTypes.Normalize(stockType);
        switch (type)
        {
            case StockTypes.DutyPaid:
                return (StockStatuses.Available, CustomsStatuses.DutyPaid);
            case StockTypes.Bonded:
                return (StockStatuses.Available, CustomsStatuses.Bonded);
            case StockTypes.Inspect:
                return (StockStatuses.Inspect, InferCustoms(customsRegime));
            case StockTypes.Defect:
                return (StockStatuses.Defect, InferCustoms(customsRegime));
            case StockTypes.Return:
                return (StockStatuses.Return, InferCustoms(customsRegime));
            default:
                // 显式 unknown / 非法值：最低承诺，不误标完税或保税（FIX-09 口径）。
                // 注意 null/空串已被 StockTypes.Normalize 兜底为 duty_paid，不会落到这里，
                // 从而与系统既有 Normalize 口径保持一致（双写派生不能产生第二套口径）。
                return (StockStatuses.Available, CustomsStatuses.None);
        }
    }

    /// <summary>
    /// 双维度 → 兼容单值。质量状态优先（单字段无法同时表达两维度，
    /// 这正是删除 StockType 前的固有限制）；仅 available 时按监管状态取值。
    /// available+none 无单值对应，兜底 duty_paid（与 StockTypes.Normalize 默认一致）。
    /// </summary>
    public static string ToStockType(string? stockStatus, string? customsStatus)
    {
        var quality = StockStatuses.Normalize(stockStatus);
        if (quality != StockStatuses.Available) return quality;

        var customs = CustomsStatuses.Normalize(customsStatus);
        return customs switch
        {
            CustomsStatuses.Bonded => StockTypes.Bonded,
            CustomsStatuses.DutyPaid => StockTypes.DutyPaid,
            _ => StockTypes.DutyPaid,
        };
    }

    /// <summary>两维度是否与给定单值兼容（用于校验派生结果、回退判断）。</summary>
    public static bool Matches(string? stockType, string? stockStatus, string? customsStatus)
    {
        var derived = FromStockType(stockType);
        return derived.StockStatus == StockStatuses.Normalize(stockStatus)
            && derived.CustomsStatus == CustomsStatuses.Normalize(customsStatus);
    }

    private static string InferCustoms(string? regime) =>
        CustomsStatuses.IsBondedRegime(regime) ? CustomsStatuses.Bonded : CustomsStatuses.None;
}
