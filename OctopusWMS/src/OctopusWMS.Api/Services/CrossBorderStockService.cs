using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public record CrossBorderStockRow(
    string CountryCode, long WarehouseId, string WarehouseName, string WarehouseType,
    long OwnerId, string StockType, decimal AvailableQty, decimal LockedQty,
    decimal InTransitQty, decimal TotalQty,
    string StockStatus = StockStatuses.Available,
    string CustomsStatus = CustomsStatuses.DutyPaid);

/// <summary>
/// CB-13 多仓统一库存视图：按 国家 + 仓 + 货主 + StockType 汇总，
/// 头程在途单独列示，绝不并入可售库存。
/// </summary>
public class CrossBorderStockService(WmsDbContext db, DataScopeService scope)
{
    public async Task<List<CrossBorderStockRow>> GetRowsAsync(string? countryCode, string? warehouseType, string? stockType,
        string? keyword, string? stockStatus = null, string? customsStatus = null)
    {
        // CB-40：按当前用户数据权限过滤货主（未配置 scope 时 null = 不限制）
        var allowedOwners = await scope.GetAllowedOwnerIdsAsync();
        var ownerIds = allowedOwners?.ToList() ?? [];
        var invQuery = from inv in db.Inventories
                       join wh in db.Warehouses on inv.WarehouseId equals wh.WarehouseId
                       where allowedOwners == null || ownerIds.Contains(inv.OwnerId ?? 0)
                       select new { Inv = inv, Wh = wh };
        if (!string.IsNullOrWhiteSpace(countryCode))
            invQuery = invQuery.Where(x => x.Wh.CountryCode == countryCode.Trim().ToUpperInvariant());
        if (!string.IsNullOrWhiteSpace(warehouseType))
            invQuery = invQuery.Where(x => x.Wh.WarehouseType == warehouseType.Trim().ToLowerInvariant());
        // 旧 stockType 筛选保持兼容：质量类只约束 StockStatus（监管维度由仓库决定），
        // 监管类约束 (available, 对应监管)。3.4 StockType 已不可入 EF 查询。
        if (!string.IsNullOrWhiteSpace(stockType) && StockTypes.IsValid(stockType))
        {
            var legacy = StockTypes.Normalize(stockType);
            if (legacy is StockTypes.Inspect or StockTypes.Defect or StockTypes.Return)
                invQuery = invQuery.Where(x => x.Inv.StockStatus == legacy);
            else
            {
                var (lq, lc) = StockDimensionMapper.FromStockType(legacy);
                invQuery = invQuery.Where(x => x.Inv.StockStatus == lq && x.Inv.CustomsStatus == lc);
            }
        }
        if (!string.IsNullOrWhiteSpace(stockStatus))
            invQuery = invQuery.Where(x => x.Inv.StockStatus == StockStatuses.Normalize(stockStatus));
        if (!string.IsNullOrWhiteSpace(customsStatus))
            invQuery = invQuery.Where(x => x.Inv.CustomsStatus == CustomsStatuses.Normalize(customsStatus));
        if (!string.IsNullOrWhiteSpace(keyword))
            invQuery = invQuery.Where(x => x.Wh.WarehouseName.Contains(keyword)
                                        || x.Inv.ProductName.Contains(keyword)
                                        || (x.Inv.ProductCode != null && x.Inv.ProductCode.Contains(keyword)));

        // 阶段 3.4：分组键改用权威双维度（StockType 计算属性不可入 EF 查询）；
        // DTO 的 stockType 兼容字段由双维度回推（ToCompatStockType，unknown 无损）。
        var aggregates = await invQuery
            .GroupBy(x => new { x.Wh.CountryCode, x.Wh.WarehouseId, x.Wh.WarehouseName, x.Wh.WarehouseType, Owner = x.Inv.OwnerId ?? 0, x.Inv.StockStatus, x.Inv.CustomsStatus })
            .Select(g => new
            {
                Key = g.Key,
                AvailableQty = g.Sum(x => x.Inv.Quantity - x.Inv.LockedQuantity),
                LockedQty = g.Sum(x => x.Inv.LockedQuantity),
            })
            .ToListAsync();
        var rows = aggregates.Select(g =>
        {
            var quality = StockStatuses.Normalize(g.Key.StockStatus);
            var customs = CustomsStatuses.Normalize(g.Key.CustomsStatus);
            return new CrossBorderStockRow(
                g.Key.CountryCode ?? "", g.Key.WarehouseId, g.Key.WarehouseName, g.Key.WarehouseType ?? "",
                g.Key.Owner, StockDimensionMapper.ToCompatStockType(quality, customs),
                g.AvailableQty, g.LockedQty, 0, 0, quality, customs);
        }).ToList();

        // 头程已发运未收货的数量，按目的仓 + 头程单自身库存属性归属；不计入可售。
        // FIX-09：头程单 StockType 为权威来源，不再靠关联 ASN 反推。
        var inTransit = await (from h in db.HeadwayShipments
                               join i in db.HeadwayItems on h.ShipmentId equals i.ShipmentId
                               where h.Status == "departed" || h.Status == "in_transit"
                               select new { h.DestinationWarehouseId, i.Quantity, h.StockType }).ToListAsync();
        // CB-15：调拨在途也计入在途口径（仍不进可售）
        var transferInTransit = await db.Transfers.Where(x => x.Status == "in_transit")
            .Select(x => new { x.ToWarehouseId, x.Quantity, x.StockType }).ToListAsync();

        foreach (var t in inTransit)
        {
            // FIX-09：未声明的头程属性归为 unknown，绝不默认完税；
            // 统一走 StockTypeAuthority.NormalizeForHeadway，避免与 InventoryService 出现双口径。
            var type = StockTypeAuthority.NormalizeForHeadway(t.StockType);
            var row = rows.FirstOrDefault(x => x.WarehouseId == t.DestinationWarehouseId && x.StockType == type);
            if (row is null)
            {
                var wh = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseId == t.DestinationWarehouseId);
                if (wh is null) continue;
                var (quality, customs) = StockDimensionMapper.FromStockType(type);
                row = new CrossBorderStockRow(wh.CountryCode ?? "", wh.WarehouseId, wh.WarehouseName,
                    wh.WarehouseType ?? "", 0, type, 0, 0, 0, 0, quality, customs);
                rows.Add(row);
            }
            var idx = rows.IndexOf(row);
            rows[idx] = row with { InTransitQty = row.InTransitQty + t.Quantity };
        }

        foreach (var t in transferInTransit)
        {
            var type = StockTypes.Normalize(t.StockType);
            var row = rows.FirstOrDefault(x => x.WarehouseId == t.ToWarehouseId && x.StockType == type);
            if (row is null)
            {
                var wh = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseId == t.ToWarehouseId);
                if (wh is null) continue;
                var (quality, customs) = StockDimensionMapper.FromStockType(type);
                row = new CrossBorderStockRow(wh.CountryCode ?? "", wh.WarehouseId, wh.WarehouseName,
                    wh.WarehouseType ?? "", 0, type, 0, 0, 0, 0, quality, customs);
                rows.Add(row);
            }
            var idx = rows.IndexOf(row);
            rows[idx] = row with { InTransitQty = row.InTransitQty + t.Quantity };
        }

        for (var i = 0; i < rows.Count; i++)
            rows[i] = rows[i] with
            {
                TotalQty = rows[i].AvailableQty + rows[i].LockedQty + rows[i].InTransitQty,
            };

        // 在途行是后补进来的，筛选条件必须在最终集合上再应用一次。
        // 新维度同样在这里对在途补行生效（它们无双维度列，已按单值派生）。
        var result = rows.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(countryCode))
            result = result.Where(x => x.CountryCode == countryCode.Trim().ToUpperInvariant());
        if (!string.IsNullOrWhiteSpace(warehouseType))
            result = result.Where(x => x.WarehouseType == warehouseType.Trim().ToLowerInvariant());
        if (!string.IsNullOrWhiteSpace(stockType))
            result = result.Where(x => x.StockType == StockTypes.Normalize(stockType));
        if (!string.IsNullOrWhiteSpace(stockStatus))
            result = result.Where(x => x.StockStatus == StockStatuses.Normalize(stockStatus));
        if (!string.IsNullOrWhiteSpace(customsStatus))
            result = result.Where(x => x.CustomsStatus == CustomsStatuses.Normalize(customsStatus));
        return result.OrderBy(x => x.CountryCode).ThenBy(x => x.WarehouseId).ThenBy(x => x.StockType).ToList();
    }

    public async Task<object> GetViewAsync(string? countryCode, string? warehouseType, string? stockType, string? keyword,
        string? stockStatus = null, string? customsStatus = null)
    {
        var finalRows = await GetRowsAsync(countryCode, warehouseType, stockType, keyword, stockStatus, customsStatus);
        return new { rows = finalRows, total = finalRows.Count };
    }
}
