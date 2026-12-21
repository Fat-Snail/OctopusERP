using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// YE-35 上架任务：质检放行 / 退料回库 / 余料回库后生成，系统推荐目标库位。
/// 执行时先扫库位码再扫物料码——扫错库位终端报警拦截，避免「系统里在 A 区、实物在 B 区」。
/// 库存移动统一经 StockLedgerService 留流水账。
/// </summary>
public class PutawayService(WmsDbContext db, StockLedgerService ledger)
{
    public async Task<object> GetListAsync(long? warehouseId, string? status)
    {
        var q = db.PutawayTasks.AsQueryable();
        if (warehouseId.HasValue) q = q.Where(x => x.WarehouseId == warehouseId.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.PutawayId).Take(200).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsPutawayTask? Task, string? Error)> CreateAsync(CreatePutawayRequest req, long userId)
    {
        if (req.Quantity <= 0) return (null, "上架数量必须大于 0");
        if (string.IsNullOrWhiteSpace(req.ProductCode)) return (null, "物料编码不能为空");
        var warehouse = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseId == req.WarehouseId);
        if (warehouse is null) return (null, "仓库不存在");

        var code = req.ProductCode.Trim();
        long recommendedId;
        if (req.RecommendedLocationId.HasValue)
        {
            var loc = await db.Locations.FirstOrDefaultAsync(x =>
                x.LocationId == req.RecommendedLocationId.Value && x.WarehouseId == req.WarehouseId);
            if (loc is null) return (null, "推荐库位不存在或不属于该仓库");
            recommendedId = loc.LocationId;
        }
        else
        {
            var recommended = await RecommendLocationAsync(req.WarehouseId, code);
            if (recommended is null) return (null, "该仓库没有可用的存储库位，无法推荐上架目标");
            recommendedId = recommended.LocationId;
        }

        var task = new WmsPutawayTask
        {
            TaskNo = $"PT-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            WarehouseId = req.WarehouseId,
            SourceType = string.IsNullOrWhiteSpace(req.SourceType) ? "manual" : req.SourceType.Trim().ToLowerInvariant(),
            SourceRefNo = req.SourceRefNo,
            PlmProductId = req.PlmProductId,
            ProductCode = code,
            ProductName = req.ProductName,
            Spec = req.Spec,
            Unit = req.Unit,
            Quantity = req.Quantity,
            FromLocationId = req.FromLocationId,
            RecommendedLocationId = recommendedId,
            Status = "pending",
            Remark = req.Remark,
            CreatedAt = DateTime.UtcNow,
        };
        db.PutawayTasks.Add(task);
        await db.SaveChangesAsync();
        return (task, null);
    }

    /// <summary>推荐库位：优先同物料已存放的存储库位，其次容量最大的空闲存储库位。</summary>
    private async Task<WmsLocation?> RecommendLocationAsync(long warehouseId, string productCode)
    {
        var storageZoneIds = await db.Zones
            .Where(x => x.WarehouseId == warehouseId && x.ZoneType == "storage")
            .Select(x => x.ZoneId).ToListAsync();
        var locs = await db.Locations
            .Where(x => x.WarehouseId == warehouseId && !x.IsLocked && x.Status == "available")
            .ToListAsync();
        var storage = locs.Where(x => x.ZoneId.HasValue && storageZoneIds.Contains(x.ZoneId.Value)).ToList();
        if (storage.Count == 0) storage = locs;
        if (storage.Count == 0) return null;

        var holdingId = await db.Inventories
            .Where(x => x.WarehouseId == warehouseId && x.ProductCode == productCode
                        && x.StockStatus == StockStatuses.Available && x.LocationId != null)
            .Select(x => x.LocationId!.Value).FirstOrDefaultAsync();
        return storage.FirstOrDefault(x => x.LocationId == holdingId)
               ?? storage.OrderByDescending(x => x.Capacity).First();
    }

    /// <summary>
    /// 扫码确认上架：先扫库位码再扫物料码。物料不符 / 库位不符 / 库位锁定一律拦截，
    /// 校验通过后才把库存从暂存位移动到目标库位（货与位绑定）。
    /// </summary>
    public async Task<(WmsPutawayTask? Task, string? Error)> ScanConfirmAsync(
        long taskId, string locationCode, string productCode, long userId)
    {
        var task = await db.PutawayTasks.FirstOrDefaultAsync(x => x.PutawayId == taskId);
        if (task is null) return (null, "上架任务不存在");
        if (task.Status != "pending") return (null, $"任务状态 {task.Status}，不能重复上架");

        if (!string.Equals(task.ProductCode, productCode?.Trim(), StringComparison.OrdinalIgnoreCase))
            return (null, $"物料条码不符：任务要求 {task.ProductCode}，扫描 {productCode}，已拦截");

        var locCode = locationCode?.Trim() ?? "";
        var loc = await db.Locations.FirstOrDefaultAsync(x => x.WarehouseId == task.WarehouseId && x.LocationCode == locCode);
        if (loc is null) return (null, $"库位 {locCode} 不存在");
        if (loc.IsLocked) return (null, $"库位 {locCode} 已锁定（盘点/检修），禁止上架");
        if (loc.LocationId != task.RecommendedLocationId)
        {
            var rec = await db.Locations.FirstOrDefaultAsync(x => x.LocationId == task.RecommendedLocationId);
            return (null, $"库位不符：推荐 {rec?.LocationCode ?? task.RecommendedLocationId.ToString()}，扫描 {locCode}，已拦截");
        }

        // 源库存：退料回库从 return 态取，其余从 available 态取；优先来源库位，其次无库位暂存行。
        var sourceStatus = task.SourceType == "return" ? StockStatuses.Return : StockStatuses.Available;
        var candidates = await db.Inventories
            .Where(x => x.WarehouseId == task.WarehouseId && x.ProductCode == task.ProductCode
                        && x.StockStatus == sourceStatus && x.Quantity - x.LockedQuantity >= task.Quantity)
            .ToListAsync();
        var src = candidates.FirstOrDefault(x => x.LocationId == task.FromLocationId)
                  ?? candidates.FirstOrDefault(x => x.LocationId == null)
                  ?? candidates.FirstOrDefault();
        if (src is null) return (null, $"可用库存不足（{task.ProductCode} 需 {task.Quantity}）");

        // 目标库存属性：退料回库把 return 态转为可用（重新 usable）；其余保持源属性（qc 已是 available）。
        var dstStatus = task.SourceType == "return" ? StockStatuses.Available : src.StockStatus;
        var dst = await ledger.FindByDimensionsAsync(task.WarehouseId, task.PlmProductId, task.ProductName,
            dstStatus, src.CustomsStatus, loc.LocationId, createIfMissing: true,
            productCode: task.ProductCode, spec: task.Spec, unit: task.Unit);
        if (dst is null) return (null, "目标库存行建立失败");

        var (_, outErr) = await ledger.AdjustAsync(src, -task.Quantity, "PUTAWAY", task.TaskNo, "out", userId,
            $"上架移出 {locCode}");
        if (outErr is not null) return (null, outErr);
        var (_, inErr) = await ledger.AdjustAsync(dst, task.Quantity, "PUTAWAY", task.TaskNo, "in", userId,
            $"上架绑定库位 {locCode}", unitCost: src.AverageCost);
        if (inErr is not null) return (null, inErr);

        task.Status = "done";
        task.ActualLocationId = loc.LocationId;
        task.OperatorId = userId;
        task.CompletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return (task, null);
    }

    public async Task<(WmsPutawayTask? Task, string? Error)> CancelAsync(long taskId)
    {
        var task = await db.PutawayTasks.FirstOrDefaultAsync(x => x.PutawayId == taskId);
        if (task is null) return (null, "上架任务不存在");
        if (task.Status != "pending") return (null, $"任务状态 {task.Status}，不能取消");
        task.Status = "cancelled";
        await db.SaveChangesAsync();
        return (task, null);
    }
}

public sealed record CreatePutawayRequest(
    long WarehouseId, string ProductCode, string ProductName, decimal Quantity,
    long? PlmProductId = null, string? Spec = null, string? Unit = null,
    string SourceType = "manual", string? SourceRefNo = null,
    long? FromLocationId = null, long? RecommendedLocationId = null, string? Remark = null);