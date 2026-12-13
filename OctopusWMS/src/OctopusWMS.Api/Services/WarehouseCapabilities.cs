namespace OctopusWMS.Api.Services;

/// <summary>
/// 仓类型 → 能力集映射（架构方案阶段 1）。
///
/// 设计意图：让流程按「能力」启停，而不是按仓型写 if。
/// 新增仓型时，只需在此登记能力映射 + 在 <see cref="WarehouseTypes"/> 加常量，
/// 不必改核心流程代码；跨境能力对非跨境仓天然不触发。
///
/// 当前用代码映射表起步（架构方案约束 2：不过度设计），仓型稳定后再考虑落库配置。
/// </summary>
public static class WarehouseCapabilities
{
    /// <summary>批次管理（几乎所有仓都有）。</summary>
    public const string Batch = "batch";
    /// <summary>序列号管理。</summary>
    public const string Serial = "serial";
    /// <summary>跨境报关（生成报关单 / 申报快照校验）。</summary>
    public const string CustomsDeclaration = "customs_declaration";
    /// <summary>保税台账。</summary>
    public const string BondedLedger = "bonded_ledger";
    /// <summary>多币种结算。</summary>
    public const string MultiCurrency = "multi_currency";
    /// <summary>线边拉动（按工单/产线补料）。</summary>
    public const string LineSidePull = "line_side_pull";
    /// <summary>前置补货（作为前置仓被补货）。</summary>
    public const string ForwardReplenish = "forward_replenish";
    /// <summary>可作为补货目标仓（补货建议的 target）。</summary>
    public const string ReplenishmentTarget = "replenishment_target";

    /// <summary>所有能力项，供校验 / 展示使用。</summary>
    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
    {
        Batch, Serial, CustomsDeclaration, BondedLedger,
        MultiCurrency, LineSidePull, ForwardReplenish, ReplenishmentTarget,
    };

    /// <summary>仓型 → 能力集。未知仓型按最小能力集（Batch）兜底，保证流程不会因脏数据崩。</summary>
    private static readonly Dictionary<string, IReadOnlySet<string>> ByType = new(StringComparer.OrdinalIgnoreCase)
    {
        [WarehouseTypes.Domestic] = Set(Batch),
        [WarehouseTypes.Bonded] = Set(Batch, CustomsDeclaration, BondedLedger, MultiCurrency, ReplenishmentTarget),
        [WarehouseTypes.Overseas] = Set(Batch, CustomsDeclaration, MultiCurrency, ReplenishmentTarget),
        [WarehouseTypes.Fba] = Set(Batch, CustomsDeclaration, MultiCurrency, ReplenishmentTarget),
        [WarehouseTypes.ThirdParty] = Set(Batch, MultiCurrency),
        // 前置仓 / 线边仓为规划仓型：先按架构方案登记能力，流程侧即可按能力识别。
        [WarehouseTypes.Forward] = Set(Batch, ForwardReplenish, ReplenishmentTarget),
        [WarehouseTypes.LineSide] = Set(Batch, LineSidePull),
    };

    private static IReadOnlySet<string> Set(params string[] caps) =>
        new HashSet<string>(caps, StringComparer.OrdinalIgnoreCase);

    /// <summary>取某仓型的能力集；null/未知仓型返回最小能力集（Batch）。</summary>
    public static IReadOnlySet<string> CapabilitiesOf(string? warehouseType) =>
        warehouseType is not null && ByType.TryGetValue(warehouseType.Trim(), out var caps) ? caps : Set(Batch);

    /// <summary>流程侧门禁：该仓型是否具备某能力。</summary>
    public static bool Has(string? warehouseType, string capability) =>
        CapabilitiesOf(warehouseType).Contains(capability);

    /// <summary>
    /// 补货目标仓的仓型优先级：只认「具备补货目标能力」的仓型，
    /// 并给出确定性顺序，供 ReplenishmentService 按能力挑选，替代写死的仓型链。
    /// </summary>
    public static IReadOnlyList<string> ReplenishmentTargetPriority() =>
        ByType.Where(kv => kv.Value.Contains(ReplenishmentTarget))
            .Select(kv => kv.Key)
            .OrderBy(t => t switch
            {
                WarehouseTypes.Overseas => 0,
                WarehouseTypes.Bonded => 1,
                WarehouseTypes.Forward => 2,
                _ => 9,
            })
            .ThenBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
