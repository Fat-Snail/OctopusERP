using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public static class StockTypes
{
    public const string DutyPaid = "duty_paid";
    public const string Bonded = "bonded";
    public const string Inspect = "inspect";
    public const string Defect = "defect";
    public const string Return = "return";
    /// <summary>FIX-09：无法确定库存属性时的显式占位，避免把未知头程在途错标为完税。</summary>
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
    /// </summary>
    public static string NormalizeForHeadway(string? type) =>
        !string.IsNullOrWhiteSpace(type) && IsValid(type) ? Normalize(type) : Unknown;
}

/// <summary>
/// CB-11 库存分账守卫：库存按 StockType 隔离，任何增减都必须经此服务并留下流水账。
/// </summary>
public class StockLedgerService(WmsDbContext db)
{
    /// <summary>按库存属性定位库存记录，绝不跨属性合并。</summary>
    public async Task<WmsInventory?> FindAsync(
        long warehouseId, long? plmProductId, string productName, string stockType,
        long? locationId = null, bool createIfMissing = false,
        string? productCode = null, string? spec = null, string? unit = null)
    {
        var type = StockTypes.Normalize(stockType);
        if (!StockTypes.IsValid(type)) return null;

        var q = db.Inventories.Where(x => x.WarehouseId == warehouseId && x.StockType == type);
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
            StockType = type, Quantity = 0, LockedQuantity = 0, SafetyStock = 0,
            UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.Add(inv);
        return inv;
    }

    /// <summary>跨属性操作的显式拦截。</summary>
    public static string? AssertType(WmsInventory inv, string requestedType) =>
        StockTypes.Normalize(inv.StockType) == StockTypes.Normalize(requestedType)
            ? null
            : $"库存属性不匹配：目标库存为 {inv.StockType}，操作要求 {StockTypes.Normalize(requestedType)}";

    /// <summary>增减库存并写流水账；调用方负责 SaveChanges，保证库存与账本同事务。</summary>
    public async Task<(decimal Balance, string? Error)> AdjustAsync(
        WmsInventory inv, decimal delta, string refType, string refNo,
        string changeType = "in", long? operatorId = null, string? remark = null)
    {
        var type = StockTypes.Normalize(inv.StockType);
        if (!StockTypes.IsValid(type)) return (inv.Quantity, $"未知库存属性 {inv.StockType}");
        if (delta == 0) return (inv.Quantity, null);
        if (delta < 0 && inv.Quantity + delta < 0)
            return (inv.Quantity, $"{type} 库存不足（当前 {inv.Quantity}，需要 {-delta}）");

        inv.Quantity += delta;
        inv.UpdatedAt = DateTime.UtcNow;

        var regime = await db.Warehouses.Where(x => x.WarehouseId == inv.WarehouseId)
            .Select(x => x.CustomsRegime ?? "").FirstOrDefaultAsync() ?? "";
        db.BondedLedgers.Add(new WmsBondedLedger
        {
            WarehouseId = inv.WarehouseId, Inventory = inv,
            PlmProductId = inv.PlmProductId, ProductName = inv.ProductName,
            StockType = type, CustomsRegime = regime,
            ChangeType = changeType, Quantity = delta, BalanceAfter = inv.Quantity,
            RefType = refType, RefNo = refNo, OperatorId = operatorId, Remark = remark,
            CreatedAt = DateTime.UtcNow,
        });
        return (inv.Quantity, null);
    }

    public async Task<List<WmsBondedLedger>> QueryAsync(
        long? warehouseId, string? stockType, long? plmProductId, string? refNo, int take = 200)
    {
        var q = db.BondedLedgers.AsQueryable();
        if (warehouseId.HasValue) q = q.Where(x => x.WarehouseId == warehouseId.Value);
        if (!string.IsNullOrWhiteSpace(stockType))
            q = q.Where(x => x.StockType == StockTypes.Normalize(stockType));
        if (plmProductId.HasValue) q = q.Where(x => x.PlmProductId == plmProductId.Value);
        if (!string.IsNullOrWhiteSpace(refNo)) q = q.Where(x => x.RefNo.Contains(refNo));
        return await q.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.LedgerId).Take(take).ToListAsync();
    }
}
