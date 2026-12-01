using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public class InventoryService(WmsDbContext db)
{
    public async Task<object> GetListAsync(long? warehouseId, string? keyword, int pageNum, int pageSize)
    {
        // 列表页需要仓库名/SKU/占用/可用量，实体本身没有这些字段，必须投影成前端契约 DTO。
        var q = from inv in db.Inventories
                join wh in db.Warehouses on inv.WarehouseId equals wh.WarehouseId into whs
                from wh in whs.DefaultIfEmpty()
                select new { Inv = inv, WarehouseName = wh == null ? string.Empty : wh.WarehouseName };
        if (warehouseId.HasValue)
            q = q.Where(x => x.Inv.WarehouseId == warehouseId.Value);
        if (!string.IsNullOrWhiteSpace(keyword))
            q = q.Where(x => x.Inv.ProductName.Contains(keyword)
                          || (x.Inv.ProductCode != null && x.Inv.ProductCode.Contains(keyword))
                          || x.WarehouseName.Contains(keyword));

        var total = await q.CountAsync();
        var list = await q.OrderByDescending(x => x.Inv.UpdatedAt)
            .Skip((pageNum - 1) * pageSize).Take(pageSize)
            .Select(x => new InventoryListItem
            {
                InventoryId = x.Inv.InventoryId,
                WarehouseId = x.Inv.WarehouseId,
                WarehouseName = x.WarehouseName,
                PlmProductId = x.Inv.PlmProductId,
                ProductName = x.Inv.ProductName,
                Sku = x.Inv.ProductCode,
                Quantity = x.Inv.Quantity,
                ReservedQuantity = x.Inv.LockedQuantity,
                AvailableQuantity = x.Inv.Quantity - x.Inv.LockedQuantity,
                Unit = x.Inv.Unit,
                SafetyStock = x.Inv.SafetyStock,
                UpdatedAt = x.Inv.UpdatedAt,
            })
            .ToListAsync();
        return new { rows = list, total };
    }

    public async Task<object> GetSummaryAsync()
    {
        var warehouseCount = await db.Warehouses.CountAsync(x => x.Status == "active");
        var skuCount = await db.Inventories.Select(x => x.PlmProductId ?? -x.InventoryId).Distinct().CountAsync();
        var totalQty = await db.Inventories.SumAsync(x => x.Quantity);
        var lowStockCount = await db.Inventories.CountAsync(x => x.Quantity <= x.SafetyStock);
        return new { warehouseCount, skuCount, totalQty, lowStockCount };
    }

    public async Task<List<InventoryListItem>> GetLowStockAsync() =>
        await (from inv in db.Inventories.Where(x => x.Quantity <= x.SafetyStock)
               join wh in db.Warehouses on inv.WarehouseId equals wh.WarehouseId into whs
               from wh in whs.DefaultIfEmpty()
               select new InventoryListItem
               {
                   InventoryId = inv.InventoryId,
                   WarehouseId = inv.WarehouseId,
                   WarehouseName = wh == null ? string.Empty : wh.WarehouseName,
                   PlmProductId = inv.PlmProductId,
                   ProductName = inv.ProductName,
                   Sku = inv.ProductCode,
                   Quantity = inv.Quantity,
                   ReservedQuantity = inv.LockedQuantity,
                   AvailableQuantity = inv.Quantity - inv.LockedQuantity,
                   Unit = inv.Unit,
                   SafetyStock = inv.SafetyStock,
                   UpdatedAt = inv.UpdatedAt,
               }).ToListAsync();

    public async Task<WmsInventory?> AdjustAsync(long inventoryId, decimal delta, string reason)
    {
        var inv = await db.Inventories.FindAsync(inventoryId);
        if (inv is null) return null;
        inv.Quantity += delta;
        if (inv.Quantity < 0) inv.Quantity = 0;
        inv.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return inv;
    }

    /// <summary>批量按 PlmProductId 汇总库存（跨仓相加；返回 totalQty / availableQty / lockedQty / warehouseCount）</summary>
    public async Task<List<ProductStockSummary>> GetByProductsAsync(IEnumerable<long> productIds)
    {
        var ids = productIds.Where(x => x > 0).Distinct().ToList();
        if (ids.Count == 0) return new();

        var rows = await db.Inventories
            .Where(x => x.PlmProductId.HasValue && ids.Contains(x.PlmProductId!.Value))
            .ToListAsync();

        return rows
            .GroupBy(x => x.PlmProductId!.Value)
            .Select(g => new ProductStockSummary
            {
                PlmProductId = g.Key,
                TotalQty = g.Sum(x => x.Quantity),
                AvailableQty = g.Sum(x => x.Quantity - x.LockedQuantity),
                LockedQty = g.Sum(x => x.LockedQuantity),
                WarehouseCount = g.Select(x => x.WarehouseId).Distinct().Count(),
            })
            .ToList();
    }
}

/// <summary>库存列表前端契约：补齐实体上没有的仓库名/SKU/占用/可用量字段</summary>
public record InventoryListItem
{
    public long InventoryId { get; set; }
    public long WarehouseId { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Sku { get; set; }
    public decimal Quantity { get; set; }
    public decimal ReservedQuantity { get; set; }
    public decimal AvailableQuantity { get; set; }
    public string? Unit { get; set; }
    public decimal SafetyStock { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public record ProductStockSummary
{
    public long PlmProductId { get; set; }
    public decimal TotalQty { get; set; }
    public decimal AvailableQty { get; set; }
    public decimal LockedQty { get; set; }
    public int WarehouseCount { get; set; }
}
