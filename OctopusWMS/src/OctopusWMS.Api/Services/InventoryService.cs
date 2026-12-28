using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public class InventoryService(WmsDbContext db, StockLedgerService ledger, OmsOrderLockClient? omsLocks = null)
{
    public async Task<object> GetListAsync(long? warehouseId, string? keyword, int pageNum, int pageSize,
        string? stockType = null, string? stockStatus = null, string? customsStatus = null, string? rules = null,
        string? orderBy = null, string? orderDir = null)
    {
        // 列表页需要仓库名/编码/SKU/占用/可用量，实体本身没有这些字段，必须投影成前端契约 DTO。
        var invQuery = WmsFilterSpecs.Apply(db.Inventories.AsQueryable(), rules);
        var q = from inv in invQuery
                join wh in db.Warehouses on inv.WarehouseId equals wh.WarehouseId into whs
                from wh in whs.DefaultIfEmpty()
                select new
                {
                    Inv = inv,
                    WarehouseName = wh == null ? string.Empty : wh.WarehouseName,
                    WarehouseCode = wh == null ? string.Empty : wh.WarehouseCode,
                };
        if (warehouseId.HasValue)
            q = q.Where(x => x.Inv.WarehouseId == warehouseId.Value);
        // 旧 stockType 筛选保持兼容：质量类只约束 StockStatus（监管维度由仓库决定），
        // 监管类约束 (available, 对应监管)。3.4 StockType 已不可入 EF 查询。
        if (!string.IsNullOrWhiteSpace(stockType) && StockTypes.IsValid(stockType))
        {
            var legacy = StockTypes.Normalize(stockType);
            if (legacy is StockTypes.Inspect or StockTypes.Defect or StockTypes.Return)
                q = q.Where(x => x.Inv.StockStatus == legacy);
            else
            {
                var (lq, lc) = StockDimensionMapper.FromStockType(legacy);
                q = q.Where(x => x.Inv.StockStatus == lq && x.Inv.CustomsStatus == lc);
            }
        }
        if (!string.IsNullOrWhiteSpace(stockStatus))
            q = q.Where(x => x.Inv.StockStatus == StockStatuses.Normalize(stockStatus));
        if (!string.IsNullOrWhiteSpace(customsStatus))
            q = q.Where(x => x.Inv.CustomsStatus == CustomsStatuses.Normalize(customsStatus));
        if (!string.IsNullOrWhiteSpace(keyword))
            q = q.Where(x => x.Inv.ProductName.Contains(keyword)
                          || (x.Inv.ProductCode != null && x.Inv.ProductCode.Contains(keyword))
                          || x.WarehouseName.Contains(keyword));

        var total = await q.CountAsync();
        // 锁库数量来自 OMS 跨系统反查，不在 WMS 表中；按该列排序时先取满足条件的全量行，
        // 一次性补齐锁库量后再排序、分页，保证排序覆盖全部匹配记录而非仅当前页。
        var sortByOrderLocks = string.Equals(orderBy, "orderLockQty", StringComparison.OrdinalIgnoreCase)
            && omsLocks is not null;
        var safePageNum = Math.Max(1, pageNum);
        var safePageSize = Math.Max(1, pageSize);
        var pageQuery = sortByOrderLocks
            ? q.OrderByDescending(x => x.Inv.UpdatedAt)
            : q.OrderByDescending(x => x.Inv.UpdatedAt)
                .Skip((safePageNum - 1) * safePageSize).Take(safePageSize);
        // 投影到内存后再用统一口径派生双维度（EF 无法翻译自定义方法）。
        var page = await pageQuery
            .Select(x => new { x.Inv, x.WarehouseName, x.WarehouseCode })
            .ToListAsync();
        var list = page.Select(x =>
        {
            var (quality, customs) = StockDimensionReader.Read(x.Inv);
            return new InventoryListItem
            {
                InventoryId = x.Inv.InventoryId,
                WarehouseId = x.Inv.WarehouseId,
                WarehouseName = x.WarehouseName,
                WarehouseCode = x.WarehouseCode,
                PlmProductId = x.Inv.PlmProductId,
                ProductName = x.Inv.ProductName,
                Sku = x.Inv.ProductCode,
                StockType = x.Inv.StockType,
                StockStatus = quality,
                CustomsStatus = customs,
                Quantity = x.Inv.Quantity,
                ReservedQuantity = x.Inv.LockedQuantity,
                AvailableQuantity = x.Inv.Quantity - x.Inv.LockedQuantity,
                Unit = x.Inv.Unit,
                SafetyStock = x.Inv.SafetyStock,
                UpdatedAt = x.Inv.UpdatedAt,
            };
        }).ToList();

        // 跨系统补充 OMS 订单锁库数量（按 SKU + 仓库码），供库存查询展示并下钻订单/归属公司/销售。
        if (omsLocks is not null)
        {
            var heldByKey = await omsLocks.GetSummaryAsync(
                list.Where(x => !string.IsNullOrWhiteSpace(x.Sku))
                    .Select(x => (x.Sku!, x.WarehouseCode)));
            foreach (var row in list)
                if (!string.IsNullOrWhiteSpace(row.Sku))
                    row.OrderLockQty = heldByKey.GetValueOrDefault($"{row.Sku}|{row.WarehouseCode}");
        }
        if (sortByOrderLocks)
        {
            var desc = !string.Equals(orderDir, "asc", StringComparison.OrdinalIgnoreCase);
            list = (desc
                ? list.OrderByDescending(x => x.OrderLockQty).ThenByDescending(x => x.UpdatedAt)
                : list.OrderBy(x => x.OrderLockQty).ThenByDescending(x => x.UpdatedAt))
                .Skip((safePageNum - 1) * safePageSize).Take(safePageSize).ToList();
        }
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

    public async Task<List<InventoryListItem>> GetLowStockAsync()
    {
        var rows = await (from inv in db.Inventories.Where(x => x.Quantity <= x.SafetyStock)
                          join wh in db.Warehouses on inv.WarehouseId equals wh.WarehouseId into whs
                          from wh in whs.DefaultIfEmpty()
                          select new
                          {
                              Inv = inv,
                              WarehouseName = wh == null ? string.Empty : wh.WarehouseName,
                              WarehouseCode = wh == null ? string.Empty : wh.WarehouseCode,
                          })
                         .ToListAsync();
        return rows.Select(x =>
        {
            var (quality, customs) = StockDimensionReader.Read(x.Inv);
            return new InventoryListItem
            {
                InventoryId = x.Inv.InventoryId,
                WarehouseId = x.Inv.WarehouseId,
                WarehouseName = x.WarehouseName,
                WarehouseCode = x.WarehouseCode,
                PlmProductId = x.Inv.PlmProductId,
                ProductName = x.Inv.ProductName,
                Sku = x.Inv.ProductCode,
                StockType = x.Inv.StockType,
                StockStatus = quality,
                CustomsStatus = customs,
                Quantity = x.Inv.Quantity,
                ReservedQuantity = x.Inv.LockedQuantity,
                AvailableQuantity = x.Inv.Quantity - x.Inv.LockedQuantity,
                Unit = x.Inv.Unit,
                SafetyStock = x.Inv.SafetyStock,
                UpdatedAt = x.Inv.UpdatedAt,
            };
        }).ToList();
    }

    public async Task<WmsInventory?> AdjustAsync(long inventoryId, decimal delta, string reason)
    {
        var inv = await db.Inventories.FindAsync(inventoryId);
        if (inv is null) return null;
        var (_, error) = await ledger.AdjustAsync(inv, delta, "ADJUST", reason ?? "手动调整",
            delta >= 0 ? "in" : "out");
        if (error is not null) return null;
        await db.SaveChangesAsync();
        return inv;
    }

    /// <summary>CB-14：冻结/解冻占用量（不改变实物库存，冻结量不得超过库存量）。</summary>
    public async Task<WmsInventory?> FreezeAsync(long inventoryId, decimal lockedQty)
    {
        var inv = await db.Inventories.FindAsync(inventoryId);
        if (inv is null) return null;
        if (lockedQty < 0 || lockedQty > inv.Quantity) return null;
        inv.LockedQuantity = lockedQty;
        inv.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return inv;
    }

    /// <summary>
    /// 按 PlmProductId 列出可被冻结的库存行（供零售商城按 PLM SKU 定位 InventoryId）。
    /// </summary>
    public async Task<List<WmsInventoryRow>> GetRowsByProductAsync(long plmProductId)
        => await db.Inventories
            .Where(x => x.PlmProductId == plmProductId)
            .Select(x => new WmsInventoryRow(x.InventoryId, x.ProductCode,
                x.Quantity, x.LockedQuantity, x.Quantity - x.LockedQuantity, x.WarehouseId))
            .ToListAsync();

    /// <summary>
    /// 增量冻结：在现有 LockedQuantity 上叠加 delta（可负=释放），不覆写他人锁。
    /// 与 <see cref="FreezeAsync"/>（绝对值语义）区分，供跨系统按增量占用库存。
    /// </summary>
    public async Task<WmsInventoryRow?> FreezeDeltaAsync(long inventoryId, decimal delta)
    {
        var inv = await db.Inventories.FindAsync(inventoryId);
        if (inv is null) return null;
        var target = inv.LockedQuantity + delta;
        if (target < 0 || target > inv.Quantity) return null;   // 超界
        inv.LockedQuantity = target;
        inv.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return new WmsInventoryRow(inv.InventoryId, inv.ProductCode,
            inv.Quantity, inv.LockedQuantity, inv.Quantity - inv.LockedQuantity, inv.WarehouseId);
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

    /// <summary>
    /// P1b：按 PlmProductId 返回分仓实时仓储明细。
    /// 包含库存属性、数量/锁定/可用、在途（头程 + 调拨，不并入可售）与库龄分桶。
    /// 供 PLM 商品详情页"实时仓储"面板拉取。
    /// </summary>
    public async Task<List<ProductStockDetail>> GetDetailsByProductAsync(long plmProductId)
    {
        if (plmProductId <= 0) return [];

        var invRows = await (from inv in db.Inventories
                             join wh in db.Warehouses on inv.WarehouseId equals wh.WarehouseId into whs
                             from wh in whs.DefaultIfEmpty()
                             where inv.PlmProductId == plmProductId
                             select new
                             {
                                 inv.InventoryId, inv.WarehouseId,
                                 WarehouseName = wh == null ? string.Empty : wh.WarehouseName,
                                 CountryCode = wh == null ? string.Empty : wh.CountryCode,
                                 inv.StockType, inv.StockStatus, inv.CustomsStatus,
                                 inv.Quantity, inv.LockedQuantity,
                                 inv.SafetyStock, SkuCodeFallback = (string?)inv.ProductCode,
                                 inv.FirstReceivedAt, inv.LastReceivedAt, inv.LastMoveAt, inv.UpdatedAt,
                             }).ToListAsync();

        var details = invRows.Select(x =>
        {
            var (quality, customs) = StockDimensionReader.Read(x.StockType, x.StockStatus, x.CustomsStatus);
            return new ProductStockDetail(
                x.WarehouseId, x.WarehouseName, x.CountryCode ?? string.Empty, x.StockType,
                x.SkuCodeFallback ?? string.Empty,
                x.Quantity, x.LockedQuantity, x.Quantity - x.LockedQuantity, 0m,
                x.SafetyStock, AgeBucket(x.FirstReceivedAt ?? x.UpdatedAt), quality, customs);
        }).ToList();

        // 头程在途：按目的仓归集（头程明细按 PLM 商品维度关联）
        var headwayInTransit = await (from h in db.HeadwayShipments
                                      join i in db.HeadwayItems on h.ShipmentId equals i.ShipmentId
                                      join wh in db.Warehouses on h.DestinationWarehouseId equals wh.WarehouseId into whs
                                      from wh in whs.DefaultIfEmpty()
                                      where (h.Status == "departed" || h.Status == "in_transit")
                                            && i.PlmProductId == plmProductId
                                      select new
                                      {
                                          WarehouseId = h.DestinationWarehouseId,
                                          WarehouseName = wh == null ? string.Empty : wh.WarehouseName,
                                          CountryCode = wh == null ? string.Empty : wh.CountryCode,
                                          i.Quantity,
                                          h.StockType,
                                      }).ToListAsync();
        foreach (var t in headwayInTransit)
        {
            // FIX-09：头程单自身属性为权威来源，未声明归 unknown——此前此处硬编码 duty_paid，
            // 会把保税/未声明头程在途错标为完税，与跨境库存总览口径不一致。
            // 统一走 StockTypeAuthority.NormalizeForHeadway（FIX-09 唯一权威口径）。
            var type = StockTypeAuthority.NormalizeForHeadway(t.StockType);
            var row = details.FirstOrDefault(x => x.WarehouseId == t.WarehouseId && x.StockType == type);
            if (row is null)
            {
                var (quality, customs) = StockDimensionMapper.FromStockType(type);
                row = new ProductStockDetail(t.WarehouseId, t.WarehouseName, t.CountryCode ?? string.Empty,
                    type, string.Empty, 0, 0, 0, 0, 0, "无库存记录", quality, customs);
                details.Add(row);
            }
            var idx = details.IndexOf(row);
            details[idx] = row with { InTransitQty = row.InTransitQty + t.Quantity };
        }

        // 调拨在途（按 PLM 商品精确匹配）
        var transferInTransit = await (from t in db.Transfers
                                       join wh in db.Warehouses on t.ToWarehouseId equals wh.WarehouseId into whs
                                       from wh in whs.DefaultIfEmpty()
                                       where t.Status == "in_transit" && t.PlmProductId == plmProductId
                                       select new
                                       {
                                           WarehouseId = t.ToWarehouseId,
                                           WarehouseName = wh == null ? string.Empty : wh.WarehouseName,
                                           CountryCode = wh == null ? string.Empty : wh.CountryCode,
                                           t.Quantity, t.StockType,
                                       }).ToListAsync();
        foreach (var t in transferInTransit)
        {
            var type = StockTypes.Normalize(t.StockType);
            var row = details.FirstOrDefault(x => x.WarehouseId == t.WarehouseId && x.StockType == type);
            if (row is null)
            {
                var (quality, customs) = StockDimensionMapper.FromStockType(type);
                row = new ProductStockDetail(t.WarehouseId, t.WarehouseName, t.CountryCode ?? string.Empty,
                    type, string.Empty, 0, 0, 0, 0, 0, "无库存记录", quality, customs);
                details.Add(row);
            }
            var idx = details.IndexOf(row);
            details[idx] = row with { InTransitQty = row.InTransitQty + t.Quantity };
        }

        return details.OrderBy(x => x.WarehouseName).ThenBy(x => x.StockType).ToList();
    }

    private static string AgeBucket(DateTime since)
    {
        var days = (DateTime.UtcNow - since).Days;
        if (days <= 30) return "0-30天";
        if (days <= 90) return "31-90天";
        if (days <= 180) return "91-180天";
        return "180天以上";
    }
}

/// <summary>库存列表前端契约：补齐实体上没有的仓库名/SKU/占用/可用量字段</summary>
public record InventoryListItem
{
    public long InventoryId { get; set; }
    public long WarehouseId { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public string WarehouseCode { get; set; } = string.Empty;
    public long? PlmProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Sku { get; set; }
    public string StockType { get; set; } = StockTypes.DutyPaid;
    /// <summary>阶段 3.2：质量/可用状态（读取口径见 StockDimensionReader）。</summary>
    public string StockStatus { get; set; } = StockStatuses.Available;
    /// <summary>阶段 3.2：海关监管状态。</summary>
    public string CustomsStatus { get; set; } = CustomsStatuses.DutyPaid;
    public decimal Quantity { get; set; }
    /// <summary>WMS 自身冻结量。</summary>
    public decimal ReservedQuantity { get; set; }
    public decimal AvailableQuantity { get; set; }
    /// <summary>OMS 订单模拟锁库持有量（按 SKU + 仓库码反查，可下钻订单/归属公司/销售）。</summary>
    public int OrderLockQty { get; set; }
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

/// <summary>P1b：单商品分仓实时库存明细（在途单列，不并入可售）。</summary>
public record ProductStockDetail(
    long WarehouseId,
    string WarehouseName,
    string CountryCode,
    string StockType,
    string Sku,
    decimal Quantity,
    decimal LockedQty,
    decimal AvailableQty,
    decimal InTransitQty,
    decimal SafetyStock,
    string AgeBucket,
    string StockStatus = StockStatuses.Available,
    string CustomsStatus = CustomsStatuses.DutyPaid);

/// <summary>内部接口：单条库存行快照（供零售商城定位与增量冻结）。</summary>
public record WmsInventoryRow(
    long InventoryId,
    string? ProductCode,
    decimal Quantity,
    decimal LockedQuantity,
    decimal AvailableQuantity,
    long WarehouseId);
