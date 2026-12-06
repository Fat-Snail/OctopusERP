using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public record CrossBorderStockRow(
    string CountryCode, long WarehouseId, string WarehouseName, string WarehouseType,
    long OwnerId, string StockType, decimal AvailableQty, decimal LockedQty,
    decimal InTransitQty, decimal TotalQty);

/// <summary>
/// CB-13 多仓统一库存视图：按 国家 + 仓 + 货主 + StockType 汇总，
/// 头程在途单独列示，绝不并入可售库存。
/// </summary>
public class CrossBorderStockService(WmsDbContext db, DataScopeService scope)
{
    public async Task<List<CrossBorderStockRow>> GetRowsAsync(string? countryCode, string? warehouseType, string? stockType, string? keyword)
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
        if (!string.IsNullOrWhiteSpace(stockType))
            invQuery = invQuery.Where(x => x.Inv.StockType == StockTypes.Normalize(stockType));
        if (!string.IsNullOrWhiteSpace(keyword))
            invQuery = invQuery.Where(x => x.Wh.WarehouseName.Contains(keyword)
                                        || x.Inv.ProductName.Contains(keyword)
                                        || (x.Inv.ProductCode != null && x.Inv.ProductCode.Contains(keyword)));

        var grouped = await invQuery
            .GroupBy(x => new { x.Wh.CountryCode, x.Wh.WarehouseId, x.Wh.WarehouseName, x.Wh.WarehouseType, Owner = x.Inv.OwnerId ?? 0, x.Inv.StockType })
            .Select(g => new CrossBorderStockRow(
                g.Key.CountryCode ?? "", g.Key.WarehouseId, g.Key.WarehouseName, g.Key.WarehouseType ?? "",
                g.Key.Owner, g.Key.StockType,
                g.Sum(x => x.Inv.Quantity - x.Inv.LockedQuantity),
                g.Sum(x => x.Inv.LockedQuantity), 0, 0))
            .ToListAsync();

        // 头程已发运未收货的数量，按目的仓 + ASN 库存属性归属；不计入可售。
        var inTransit = await (from h in db.HeadwayShipments
                               join i in db.HeadwayItems on h.ShipmentId equals i.ShipmentId
                               where h.Status == "departed" || h.Status == "in_transit"
                               select new { h.DestinationWarehouseId, i.Quantity, h.ShipmentId }).ToListAsync();
        // 同一条头程可能对应多张 ASN（如分批到货），取第一张的库存属性即可；
        // 不能用 ToDictionary（键重复会抛异常），用 GroupBy 取首项。
        var asnTypes = (await db.Asns.Where(x => x.HeadwayShipmentId.HasValue)
                .Select(x => new { x.HeadwayShipmentId!.Value, x.StockType }).ToListAsync())
            .GroupBy(x => x.Value)
            .ToDictionary(g => g.Key, g => g.First().StockType);
        // CB-15：调拨在途也计入在途口径（仍不进可售）
        var transferInTransit = await db.Transfers.Where(x => x.Status == "in_transit")
            .Select(x => new { x.ToWarehouseId, x.Quantity, x.StockType }).ToListAsync();

        foreach (var t in inTransit)
        {
            var type = asnTypes.TryGetValue(t.ShipmentId, out var st) ? StockTypes.Normalize(st) : StockTypes.DutyPaid;
            var row = grouped.FirstOrDefault(x => x.WarehouseId == t.DestinationWarehouseId && x.StockType == type);
            if (row is null)
            {
                var wh = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseId == t.DestinationWarehouseId);
                if (wh is null) continue;
                row = new CrossBorderStockRow(wh.CountryCode ?? "", wh.WarehouseId, wh.WarehouseName,
                    wh.WarehouseType ?? "", 0, type, 0, 0, 0, 0);
                grouped.Add(row);
            }
            var idx = grouped.IndexOf(row);
            grouped[idx] = row with { InTransitQty = row.InTransitQty + t.Quantity };
        }

        foreach (var t in transferInTransit)
        {
            var type = StockTypes.Normalize(t.StockType);
            var row = grouped.FirstOrDefault(x => x.WarehouseId == t.ToWarehouseId && x.StockType == type);
            if (row is null)
            {
                var wh = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseId == t.ToWarehouseId);
                if (wh is null) continue;
                row = new CrossBorderStockRow(wh.CountryCode ?? "", wh.WarehouseId, wh.WarehouseName,
                    wh.WarehouseType ?? "", 0, type, 0, 0, 0, 0);
                grouped.Add(row);
            }
            var idx = grouped.IndexOf(row);
            grouped[idx] = row with { InTransitQty = row.InTransitQty + t.Quantity };
        }

        for (var i = 0; i < grouped.Count; i++)
            grouped[i] = grouped[i] with
            {
                TotalQty = grouped[i].AvailableQty + grouped[i].LockedQty + grouped[i].InTransitQty,
            };

        // 在途行是后补进来的，筛选条件必须在最终集合上再应用一次。
        var result = grouped.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(countryCode))
            result = result.Where(x => x.CountryCode == countryCode.Trim().ToUpperInvariant());
        if (!string.IsNullOrWhiteSpace(warehouseType))
            result = result.Where(x => x.WarehouseType == warehouseType.Trim().ToLowerInvariant());
        if (!string.IsNullOrWhiteSpace(stockType))
            result = result.Where(x => x.StockType == StockTypes.Normalize(stockType));
        return result.OrderBy(x => x.CountryCode).ThenBy(x => x.WarehouseId).ThenBy(x => x.StockType).ToList();
    }

    public async Task<object> GetViewAsync(string? countryCode, string? warehouseType, string? stockType, string? keyword)
    {
        var finalRows = await GetRowsAsync(countryCode, warehouseType, stockType, keyword);
        return new { rows = finalRows, total = finalRows.Count };
    }
}
