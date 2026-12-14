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
/// 单值库存属性的权威口径（阶段 3.5.3 从 StockTypes 迁入）。
///
/// 承载：①白名单常量；②归一化/校验；③FIX-09 头程在途唯一权威口径 NormalizeForHeadway。
/// StockTypes 保留为兼容 shim（facade 委托到本类），调用方与测试可分批迁移，
/// 待全部引用清零后再物理删除 shim（阶段 3.5.4）。
///
/// 注意：本类是"单值属性快照"语义——B/C 类单据（盘点/序列号/补货建议/头程）保留该口径；
/// 库存分账的权威仍是双维度 (StockStatus, CustomsStatus)，见 StockDimensionMapper。
/// </summary>
public static class StockTypeAuthority
{
    public const string DutyPaid = "duty_paid";
    public const string Bonded = "bonded";
    public const string Inspect = "inspect";
    public const string Defect = "defect";
    public const string Return = "return";
    /// <summary>FIX-09：无法确定库存属性时的显式占位，不进 All 白名单。</summary>
    public const string Unknown = "unknown";

    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
        { DutyPaid, Bonded, Inspect, Defect, Return };

    public static string Normalize(string? type) =>
        string.IsNullOrWhiteSpace(type) ? DutyPaid : type.Trim().ToLowerInvariant();

    public static bool IsValid(string? type) => All.Contains(Normalize(type));

    /// <summary>
    /// FIX-09 头程在途库存属性的**唯一权威口径**：头程单自身声明优先，
    /// 未声明或非法值一律归 Unknown，绝不默认完税，也不用关联 ASN 反推。
    ///
    /// 所有在途归集点（CrossBorderStockService / InventoryService / HeadwayService）
    /// 必须统一走本方法，避免同一批头程在不同视图里落到不同库存属性。
    /// 与 StockDimensionMapper.NormalizeHeadway 同源：有效单值 → 归一化单值，
    /// 空/非法/unknown → Unknown（双维度侧对应 (available, none)）。
    /// </summary>
    public static string NormalizeForHeadway(string? type) =>
        !string.IsNullOrWhiteSpace(type) && IsValid(type) ? Normalize(type) : Unknown;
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

    /// <summary>
    /// 是否为「已落库的有效列值」。Normalize 会把空值兜底为 available，
    /// 但空列代表「尚未回填」而非 available——3.2 读取口径据此判断是否回退 StockType。
    /// </summary>
    public static bool IsPersisted(string? status) =>
        !string.IsNullOrWhiteSpace(status) && All.Contains(status!.Trim());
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
    /// 是否为「已落库的有效列值」。空列代表尚未回填，读取时须回退 StockType 派生。
    /// </summary>
    public static bool IsPersisted(string? status) =>
        !string.IsNullOrWhiteSpace(status) && All.Contains(status!.Trim());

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

    /// <summary>
    /// 阶段 3.4 旧单值筛选：质量类单值（inspect/defect/return/in_production）只约束 StockStatus
    /// （监管维度由仓库 regime 决定，筛选时未知，不能强行 none 而漏掉保税质量类库存）；
    /// 监管类单值（duty_paid/bonded）约束 (available, 对应监管)。unknown/非法返回 false。
    /// </summary>
    public static bool MatchesLegacyCode(
        string? stockType, string stockStatus, string customsStatus)
    {
        if (string.IsNullOrWhiteSpace(stockType) || !StockTypes.IsValid(stockType)) return false;
        var type = StockTypes.Normalize(stockType);
        var quality = StockStatuses.Normalize(stockStatus);
        var customs = CustomsStatuses.Normalize(customsStatus);
        return type switch
        {
            StockTypes.DutyPaid => quality == StockStatuses.Available && customs == CustomsStatuses.DutyPaid,
            StockTypes.Bonded => quality == StockStatuses.Available && customs == CustomsStatuses.Bonded,
            StockTypes.Inspect => quality == StockStatuses.Inspect,
            StockTypes.Defect => quality == StockStatuses.Defect,
            StockTypes.Return => quality == StockStatuses.Return,
            _ => false,
        };
    }

    /// <summary>
    /// 阶段 3.4 兼容 getter：双维度 → 旧单值表示，供过渡期 StockType 计算属性使用。
    /// 与 ToStockType 的唯一差异：available+none 返回 unknown 而非 duty_paid——
    /// 这是 FIX-09 的核心承诺（未声明头程属性绝不误标完税），必须无损往返：
    /// set unknown → (available, none) → get → unknown。
    /// </summary>
    public static string ToCompatStockType(string? stockStatus, string? customsStatus)
    {
        var quality = StockStatuses.Normalize(stockStatus);
        if (quality != StockStatuses.Available) return quality;
        var customs = CustomsStatuses.Normalize(customsStatus);
        return customs switch
        {
            CustomsStatuses.Bonded => StockTypes.Bonded,
            CustomsStatuses.DutyPaid => StockTypes.DutyPaid,
            CustomsStatuses.None => StockTypes.Unknown,
            _ => StockTypes.Unknown,
        };
    }

    /// <summary>
    /// FIX-09 头程属性归一化的双维度版本：有效单值 → 双维度；空/非法/unknown →
    /// (available, none)，绝不默认完税。单值权威口径委托 StockTypeAuthority.NormalizeForHeadway，
    /// 与三个单值归集点同源，避免两条路径漂移。
    /// </summary>
    public static (string StockStatus, string CustomsStatus) NormalizeHeadway(string? stockType) =>
        FromStockType(StockTypeAuthority.NormalizeForHeadway(stockType));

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

/// <summary>
/// 阶段 3.2：库存读取点的统一双维度口径。
///
/// 过渡期 WmsInventory 同时存在 StockType（权威写入源）与 StockStatus/CustomsStatus（派生列）。
/// 读取规则：**两列都已回填时才采用双维度列；任一列缺失则整对回退 StockType 派生**。
/// 这样既让已回填记录（尤其 D3 按仓库监管方式推断的 bonded 质量类库存）以双维度为准，
/// 又不会让未回填的存量行出现「一半维度是旧值、一半是兜底值」的半迁移状态。
///
/// 写入侧、筛选参数与分账键在 3.2 保持不变（仍走 StockType）；读取侧逐点迁到本口径，
/// 分账键切换与 StockType 删除分别在 3.3 / 3.4 单独排期。
/// </summary>
public static class StockDimensionReader
{
    /// <summary>读取有效双维度：双维度列均有效则采用，否则从 StockType 派生。</summary>
    public static (string StockStatus, string CustomsStatus) Read(
        string? stockType, string? stockStatus, string? customsStatus)
    {
        if (StockStatuses.IsPersisted(stockStatus) && CustomsStatuses.IsPersisted(customsStatus))
            return (StockStatuses.Normalize(stockStatus), CustomsStatuses.Normalize(customsStatus));
        return StockDimensionMapper.FromStockType(stockType);
    }

    /// <summary>从实现 IStockTyped 的实体读取（当前为 WmsInventory）。</summary>
    public static (string StockStatus, string CustomsStatus) Read(IStockTyped entity) =>
        Read(entity.StockType, entity.StockStatus, entity.CustomsStatus);

    /// <summary>
    /// 旧 stockType 筛选值是否命中该双维度。用 ToStockType 回推单值比较，
    /// 保证 3.2 过渡期既有 bonded / defect 等筛选参数行为不变；unknown 非法值不命中。
    /// </summary>
    public static bool MatchesLegacyFilter(string? stockTypeFilter, string stockStatus, string customsStatus)
    {
        if (string.IsNullOrWhiteSpace(stockTypeFilter)) return true;
        var filter = StockTypes.Normalize(stockTypeFilter);
        if (!StockTypes.IsValid(filter)) return false;
        return string.Equals(
            StockDimensionMapper.ToStockType(stockStatus, customsStatus), filter,
            StringComparison.OrdinalIgnoreCase);
    }
}
