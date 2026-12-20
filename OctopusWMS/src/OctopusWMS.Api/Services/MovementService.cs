using Microsoft.EntityFrameworkCore;
using OctopusCommon.Services;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>P11：库内移库 + 跨仓调拨</summary>
public class MovementService(WmsDbContext db, StockLedgerService ledger, UmcUserService umc)
{
    /// <summary>库内移库（同仓库不同库位）</summary>
    public async Task<(WmsInventory? toInventory, string? error)> MoveAsync(long inventoryId, long toLocationId, decimal quantity)
    {
        if (quantity <= 0) return (null, "数量必须大于 0");

        var src = await db.Inventories.FirstOrDefaultAsync(x => x.InventoryId == inventoryId);
        if (src is null) return (null, "源库存不存在");
        if (src.Quantity - src.LockedQuantity < quantity)
            return (null, $"可用库存不足（可用 {src.Quantity - src.LockedQuantity}，请求 {quantity}）");

        var toLocation = await db.Locations.FirstOrDefaultAsync(x => x.LocationId == toLocationId);
        if (toLocation is null) return (null, "目标库位不存在");
        if (toLocation.WarehouseId != src.WarehouseId)
            return (null, "目标库位与源库位必须在同一仓库（跨仓请用调拨）");
        if (toLocation.IsLocked) return (null, "目标库位已锁定");

        var movedCost = src.AverageCost;
        // 减源（留流水账）
        var (_, outError) = await ledger.AdjustAsync(src, -quantity, "MOVE", $"INV-{src.InventoryId}", "out");
        if (outError is not null) return (null, outError);

        // 加目标（按 仓库+库位+商品+批次+库存属性 合并，保税/完税不混）
        // 阶段 3.4：StockType 计算属性不可入 EF 查询，改按双维度匹配（不跨监管态合并）。
        var dst = await db.Inventories.FirstOrDefaultAsync(x =>
            x.WarehouseId == src.WarehouseId &&
            x.LocationId == toLocationId &&
            x.PlmProductId == src.PlmProductId &&
            x.BatchId == src.BatchId &&
            x.StockStatus == src.StockStatus && x.CustomsStatus == src.CustomsStatus);

        if (dst is null)
        {
            dst = new WmsInventory
            {
                WarehouseId = src.WarehouseId,
                LocationId = toLocationId,
                PlmProductId = src.PlmProductId,
                BatchId = src.BatchId,
                OwnerId = src.OwnerId,
                ProductName = src.ProductName,
                ProductCode = src.ProductCode,
                Spec = src.Spec,
                Unit = src.Unit,
                // 数量由下方 AdjustAsync 统一过账并写流水，不能在此预置后再加一次。
                Quantity = 0,
                LockedQuantity = 0,
                SafetyStock = src.SafetyStock,
                AverageCost = movedCost,
                // 阶段 3.4：直接复制权威双维度（避免经 StockType 计算属性往返丢组合）。
                StockStatus = src.StockStatus, CustomsStatus = src.CustomsStatus,
                UpdatedAt = DateTime.UtcNow,
            };
            db.Inventories.Add(dst);
        }
        var (_, inError) = await ledger.AdjustAsync(dst, quantity, "MOVE", $"INV-{dst.InventoryId}", "in",
            unitCost: movedCost);
        if (inError is not null) return (null, inError);

        await db.SaveChangesAsync();
        return (dst, null);
    }

    /// <summary>创建跨仓调拨单（pending）</summary>
    public async Task<WmsTransfer> CreateTransferAsync(long fromWarehouseId, long toWarehouseId, long? plmProductId,
        string productName, decimal quantity, long createdBy, string? remark, string? stockType = null)
    {
        var transfer = new WmsTransfer
        {
            StockType = StockTypes.Normalize(stockType),
            TransferCode = $"TRF-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}",
            FromWarehouseId = fromWarehouseId,
            ToWarehouseId = toWarehouseId,
            PlmProductId = plmProductId,
            ProductName = productName,
            Quantity = quantity,
            Status = "pending",
            Remark = remark,
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow,
        };
        db.Transfers.Add(transfer);
        await db.SaveChangesAsync();
        return transfer;
    }

    /// <summary>调拨发货（pending → in_transit）：从源仓扣减库存</summary>
    public async Task<(WmsTransfer? transfer, string? error)> ShipTransferAsync(long transferId)
    {
        var t = await db.Transfers.FirstOrDefaultAsync(x => x.TransferId == transferId);
        if (t is null) return (null, "调拨单不存在");
        if (t.Status != "pending") return (null, $"当前状态 {t.Status} 不能发货");

        // 阶段 3.4：调拨单 StockType 是单值快照，派生为双维度后再入库存查询。
        var (srcQuality, srcCustoms) = StockDimensionMapper.FromStockType(t.StockType);
        var src = await db.Inventories
            .Where(x => x.WarehouseId == t.FromWarehouseId && x.PlmProductId == t.PlmProductId
                     && x.StockStatus == srcQuality && x.CustomsStatus == srcCustoms)
            .OrderBy(x => x.Quantity)
            .ToListAsync();

        var available = src.Sum(x => x.Quantity - x.LockedQuantity);
        if (available < t.Quantity) return (null, $"源仓可用库存不足（可用 {available}，请求 {t.Quantity}）");

        var remaining = t.Quantity;
        var movedValue = 0m;
        foreach (var inv in src.OrderByDescending(x => x.Quantity))
        {
            if (remaining <= 0) break;
            var take = Math.Min(inv.Quantity - inv.LockedQuantity, remaining);
            var (_, error) = await ledger.AdjustAsync(inv, -take, "TRANSFER", t.TransferCode, "out");
            if (error is not null) continue;
            movedValue += take * inv.AverageCost;
            remaining -= take;
        }
        if (remaining > 0) return (null, "调拨发货库存分配未完成");

        t.Status = "in_transit";
        t.UnitCost = t.Quantity == 0 ? 0 : Math.Round(movedValue / t.Quantity, 6);
        t.ShippedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (t, null);
    }

    /// <summary>调拨收货（in_transit → received）：在目标仓增加库存</summary>
    public async Task<(WmsTransfer? transfer, string? error)> ReceiveTransferAsync(long transferId)
    {
        var t = await db.Transfers.FirstOrDefaultAsync(x => x.TransferId == transferId);
        if (t is null) return (null, "调拨单不存在");
        if (t.Status != "in_transit") return (null, $"当前状态 {t.Status} 不能收货");

        // 阶段 3.4：调拨单 StockType 是单值快照，派生为双维度后再入库存查询/写入。
        var (dstQuality, dstCustoms) = StockDimensionMapper.FromStockType(t.StockType);
        var dst = await db.Inventories.FirstOrDefaultAsync(x =>
            x.WarehouseId == t.ToWarehouseId && x.PlmProductId == t.PlmProductId
            && x.StockStatus == dstQuality && x.CustomsStatus == dstCustoms);

        if (dst is null)
        {
            dst = new WmsInventory
            {
                WarehouseId = t.ToWarehouseId,
                PlmProductId = t.PlmProductId,
                ProductName = t.ProductName,
                StockStatus = dstQuality, CustomsStatus = dstCustoms,
                Quantity = 0,
                LockedQuantity = 0,
                SafetyStock = 0,
                UpdatedAt = DateTime.UtcNow,
            };
            db.Inventories.Add(dst);
        }
        var (_, error) = await ledger.AdjustAsync(dst, t.Quantity, "TRANSFER", t.TransferCode, "in",
            unitCost: t.UnitCost);
        if (error is not null) return (null, error);

        t.Status = "received";
        t.ReceivedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (t, null);
    }

    public async Task<List<WmsTransfer>> GetListAsync(string? status)
    {
        var q = db.Transfers.AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.CreatedAt).ToListAsync();
        await umc.FillOperatorsAsync(rows);
        return rows;
    }
}
