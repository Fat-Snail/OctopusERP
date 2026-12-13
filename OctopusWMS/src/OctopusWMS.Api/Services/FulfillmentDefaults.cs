namespace OctopusWMS.Api.Services;

/// <summary>
/// 履约打分的兜底口径（阶段 0.3）：三个指标统一按「仓类型 × 目的国」维度取值。
///
/// 这里的数值是演示值，仅在 WmsFulfillmentRule 未配置对应覆盖字段时生效。
/// 业务真实口径应通过规则表配置（LeadTimeDaysOverride / ShippingCostOverride / TaxRateOverride），
/// 不要把真实数字写回本类——本类的职责是「配置缺失时的安全兜底」，保证打分不中断。
///
/// 维度统一说明：原 LeadTimeDays 按「仓库所在国 vs 目的国」判断，与另外两个指标的
/// 「仓类型」维度不一致。0.3 起统一为仓类型 × 目的国：
///   - overseas（海外仓）在目的国本地发货，时效最短；
///   - bonded（保税仓）国内保税发货，跨境时效居中；
///   - 其余（domestic/3pl/forward/line_side）按国内/跨境兜底。
/// </summary>
public static class FulfillmentDefaults
{
    /// <summary>时效（天）。兜底演示值：本地海外仓 2、保税跨境 7、其他跨境 12、国内仓 2。</summary>
    public static int LeadTimeDays(string? warehouseType, string destinationCountry)
    {
        var local = string.Equals(destinationCountry, "CN", StringComparison.OrdinalIgnoreCase);
        return warehouseType switch
        {
            WarehouseTypes.Overseas => 2,
            WarehouseTypes.Bonded => local ? 2 : 7,
            WarehouseTypes.Domestic => local ? 2 : 12,
            _ => local ? 2 : 12,
        };
    }

    /// <summary>运费（演示分值，越小越优）。兜底值：海外仓 25、保税 12、其他 40。</summary>
    public static decimal ShippingCost(string? warehouseType, string destinationCountry) => warehouseType switch
    {
        WarehouseTypes.Overseas => 25m,
        WarehouseTypes.Bonded => 12m,
        _ => 40m,
    };

    /// <summary>税率（百分比，越小越优）。兜底值：海外+US 5、海外其他 15、保税 8、其他 20。</summary>
    public static decimal TaxRate(string? warehouseType, string destinationCountry) => warehouseType switch
    {
        WarehouseTypes.Overseas => string.Equals(destinationCountry, "US", StringComparison.OrdinalIgnoreCase) ? 5m : 15m,
        WarehouseTypes.Bonded => 8m,
        _ => 20m,
    };
}
