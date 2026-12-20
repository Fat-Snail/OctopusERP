using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// 兼容 shim（阶段 3.5.3）：库存属性口径已迁至 <see cref="StockTypeAuthority"/>，
/// 本类保留为 facade 供调用方与测试分批迁移，待引用清零后在 3.5.4 物理删除。
/// 所有成员均为编译期/运行时委托，**不得在此新增逻辑或新口径**——
/// FIX-09 头程权威口径的唯一实现在 StockTypeAuthority.NormalizeForHeadway。
/// </summary>
public static class StockTypes
{
    public const string DutyPaid = StockTypeAuthority.DutyPaid;
    public const string Bonded = StockTypeAuthority.Bonded;
    public const string Inspect = StockTypeAuthority.Inspect;
    public const string Defect = StockTypeAuthority.Defect;
    public const string Return = StockTypeAuthority.Return;
    public const string Unknown = StockTypeAuthority.Unknown;

    public static readonly HashSet<string> All = StockTypeAuthority.All;

    public static string Normalize(string? type) => StockTypeAuthority.Normalize(type);

    public static bool IsValid(string? type) => StockTypeAuthority.IsValid(type);

    public static string NormalizeForHeadway(string? type) => StockTypeAuthority.NormalizeForHeadway(type);
}

/// <summary>
/// CB-11 库存分账守卫：库存按 StockType 隔离，任何增减都必须经此服务并留下流水账。
/// </summary>
public class StockLedgerService(WmsDbContext db)
{
    /// <summary>
    /// 阶段 3.3：按复合分账键定位库存记录——仓库 + 商品 + (StockStatus, CustomsStatus) + 库位。
    /// 调用方仍传单值 stockType（10 处零改动），服务内部按仓库 CustomsRegime 派生期望双维度
    /// （与 D3 存量回填口径一致，避免保税仓新建质量类库存分裂成 none/bonded 两条账）。
    /// 未回填的存量行（双维度列为空）回退按 StockType 匹配，保证过渡期不漏账。
    /// </summary>
    public async Task<WmsInventory?> FindAsync(
        long warehouseId, long? plmProductId, string productName, string stockType,
        long? locationId = null, bool createIfMissing = false,
        string? productCode = null, string? spec = null, string? unit = null)
    {
        var type = StockTypes.Normalize(stockType);
        if (!StockTypes.IsValid(type)) return null;

        var regime = await GetRegimeAsync(warehouseId);
        var (quality, customs) = StockDimensionMapper.FromStockType(type, regime);
        return await FindCoreAsync(warehouseId, plmProductId, productName, quality, customs,
            locationId, createIfMissing, productCode, spec, unit);
    }

    /// <summary>
    /// 阶段 3.3：精确复合键入口。传入双维度直接定位，可表达单值 StockType 无法区分的组合
    /// （如 (available,bonded) 与 (available,duty_paid) 同仓并存）。供清关放行等需要精确维度的场景使用。
    /// </summary>
    public async Task<WmsInventory?> FindByDimensionsAsync(
        long warehouseId, long? plmProductId, string productName,
        string stockStatus, string customsStatus,
        long? locationId = null, bool createIfMissing = false,
        string? productCode = null, string? spec = null, string? unit = null)
    {
        var quality = StockStatuses.Normalize(stockStatus);
        var customs = CustomsStatuses.Normalize(customsStatus);
        if (!StockStatuses.IsValid(quality) || !CustomsStatuses.IsValid(customs)) return null;

        return await FindCoreAsync(warehouseId, plmProductId, productName, quality, customs,
            locationId, createIfMissing, productCode, spec, unit);
    }

    /// <summary>复合键定位内核：按双维度精确匹配；新建时写入双维度。
    /// 阶段 3.4：StockType 物理列已移除，不再有单值回退分支——双维度是唯一权威。</summary>
    private async Task<WmsInventory?> FindCoreAsync(
        long warehouseId, long? plmProductId, string productName,
        string quality, string customs,
        long? locationId, bool createIfMissing,
        string? productCode, string? spec, string? unit)
    {
        var q = db.Inventories.Where(x => x.WarehouseId == warehouseId
            && x.StockStatus == quality && x.CustomsStatus == customs);
        q = plmProductId.HasValue
            ? q.Where(x => x.PlmProductId == plmProductId.Value)
            : q.Where(x => x.PlmProductId == null);
        if (!string.IsNullOrWhiteSpace(productName))
            q = q.Where(x => x.ProductName == productName);
        if (locationId.HasValue) q = q.Where(x => x.LocationId == locationId.Value);
        var inv = await q.FirstOrDefaultAsync();
        if (inv is not null || !createIfMissing) return inv;

        inv = new WmsInventory
        {
            WarehouseId = warehouseId, LocationId = locationId, PlmProductId = plmProductId,
            ProductName = productName, ProductCode = productCode, Spec = spec, Unit = unit,
            // 阶段 3.4：StockType 已是双维度的计算视图，不再写入（写它会经 setter 反向覆盖双维度，
            // 使 in_production 等无单值对应的组合被冲成 available）。双维度是唯一权威，直接赋值并 pinned。
            StockStatus = quality, CustomsStatus = customs, StockDimensionsPinned = true,
            Quantity = 0, LockedQuantity = 0, SafetyStock = 0,
            UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.Add(inv);
        return inv;
    }

    private async Task<string> GetRegimeAsync(long warehouseId) =>
        await db.Warehouses.Where(x => x.WarehouseId == warehouseId)
            .Select(x => x.CustomsRegime ?? "").FirstOrDefaultAsync() ?? "";

    /// <summary>
    /// 阶段 3.3：跨属性拦截改为双维度比较。单值 requestedType 仍按 D3 派生维度，
    /// 质量类单值（inspect/defect/return）推断 customs=none，与保税仓回填的 bonded 质量类库存
    /// 在质量维度相同即视为兼容——单值入参无法表达监管维度，不因推断差异误拦截。
    /// </summary>
    public static string? AssertType(WmsInventory inv, string requestedType)
    {
        var type = StockTypes.Normalize(requestedType);
        if (!StockTypes.IsValid(type)) return $"非法库存属性 {requestedType}";
        var (wantQuality, wantCustoms) = StockDimensionMapper.FromStockType(type);
        var (actualQuality, actualCustoms) = StockDimensionReader.Read(inv);
        var customsCompatible = wantCustoms == CustomsStatuses.None
            || wantCustoms == actualCustoms;
        return actualQuality == wantQuality && customsCompatible
            ? null
            : $"库存属性不匹配：目标库存为 {actualQuality}/{actualCustoms}，操作要求 {type}";
    }

    /// <summary>增减库存并写流水账；调用方负责 SaveChanges，保证库存与账本同事务。</summary>
    public async Task<(decimal Balance, string? Error)> AdjustAsync(
        WmsInventory inv, decimal delta, string refType, string refNo,
        string changeType = "in", long? operatorId = null, string? remark = null,
        decimal? unitCost = null)
    {
        // 阶段 3.3：以统一双维度口径校验/记账，兼容 in_production 等无单值对应的取值。
        var (quality, customs) = StockDimensionReader.Read(inv);
        if (!StockStatuses.IsValid(quality) || !CustomsStatuses.IsValid(customs))
            return (inv.Quantity, $"未知库存属性 {inv.StockStatus}/{inv.CustomsStatus}");
        if (delta == 0) return (inv.Quantity, null);
        if (unitCost < 0) return (inv.Quantity, "单位成本不能为负数");
        if (delta < 0 && inv.Quantity + delta < 0)
            return (inv.Quantity, $"{quality}/{customs} 库存不足（当前 {inv.Quantity}，需要 {-delta}）");

        var costBefore = inv.AverageCost;
        var appliedUnitCost = delta > 0 ? unitCost ?? costBefore : costBefore;
        if (delta > 0 && unitCost.HasValue)
        {
            var newQty = inv.Quantity + delta;
            inv.AverageCost = newQty <= 0
                ? 0
                : Math.Round((costBefore * inv.Quantity + unitCost.Value * delta) / newQty, 6);
        }
        inv.Quantity += delta;
        inv.UpdatedAt = DateTime.UtcNow;

        var regime = await GetRegimeAsync(inv.WarehouseId);
        db.BondedLedgers.Add(new WmsBondedLedger
        {
            WarehouseId = inv.WarehouseId, Inventory = inv,
            PlmProductId = inv.PlmProductId, ProductName = inv.ProductName,
            StockType = StockDimensionMapper.ToStockType(quality, customs), CustomsRegime = regime,
            ChangeType = changeType, Quantity = delta, BalanceAfter = inv.Quantity,
            UnitCost = Math.Round(appliedUnitCost, 6), Amount = Math.Round(delta * appliedUnitCost, 4),
            RefType = refType, RefNo = refNo, OperatorId = operatorId, Remark = remark,
            CreatedAt = DateTime.UtcNow,
        });
        return (inv.Quantity, null);
    }

    public async Task<List<WmsBondedLedger>> QueryAsync(
        long? warehouseId, string? stockType, long? plmProductId, string? refNo, int take = 200,
        string? stockStatus = null, string? customsStatus = null)
    {
        var q = db.BondedLedgers.AsQueryable();
        if (warehouseId.HasValue) q = q.Where(x => x.WarehouseId == warehouseId.Value);
        if (!string.IsNullOrWhiteSpace(stockType))
            q = q.Where(x => x.StockType == StockTypes.Normalize(stockType));
        if (plmProductId.HasValue) q = q.Where(x => x.PlmProductId == plmProductId.Value);
        if (!string.IsNullOrWhiteSpace(refNo)) q = q.Where(x => x.RefNo.Contains(refNo));
        q = q.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.LedgerId);

        // 阶段 3.3：台账双维度是 [NotMapped] 派生列，无法下推 SQL，故在内存过滤。
        // 为保证 take 语义（先过滤后取 N 条），有双维度筛选时先取回匹配 SQL 条件的行再过滤。
        var hasDimensionFilter = !string.IsNullOrWhiteSpace(stockStatus) || !string.IsNullOrWhiteSpace(customsStatus);
        if (!hasDimensionFilter)
            return await q.Take(take).ToListAsync();

        var wantQuality = string.IsNullOrWhiteSpace(stockStatus) ? null : StockStatuses.Normalize(stockStatus);
        var wantCustoms = string.IsNullOrWhiteSpace(customsStatus) ? null : CustomsStatuses.Normalize(customsStatus);
        var rows = await q.ToListAsync();
        // 台账的 StockStatus/CustomsStatus 是 [NotMapped] 属性，内部已按 StockType + CustomsRegime
        // 快照派生（D3 口径），直接复用，避免在此重复实现监管推断逻辑。
        return rows.Where(x =>
                (wantQuality is null || x.StockStatus == wantQuality)
                && (wantCustoms is null || x.CustomsStatus == wantCustoms))
            .Take(take).ToList();
    }
}
