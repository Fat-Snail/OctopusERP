using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// YE-35 余料台账（蔡明）：切割后的边角余料「赋码记账」，退回原料库余料专属货位 B-01-01。
/// 台账独立于可用库存（余料不是标准可售库存），配套拣选波次释放时按物料优先预占余料，
/// 不足部分才锁定主库新料——下次相同规格工单领料时系统优先指引领用余料。
/// </summary>
public class RemnantService(WmsDbContext db)
{
    public async Task<object> GetListAsync(long? warehouseId, string? status, string? materialCode)
    {
        var q = db.Remnants.AsQueryable();
        if (warehouseId.HasValue) q = q.Where(x => x.WarehouseId == warehouseId.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(materialCode)) q = q.Where(x => x.MaterialCode == materialCode.Trim());
        var rows = await q.OrderByDescending(x => x.RemnantId).Take(200).ToListAsync();
        var locationIds = rows.Select(x => x.LocationId).Distinct().ToList();
        var locs = await db.Locations.AsNoTracking()
            .Where(x => locationIds.Contains(x.LocationId))
            .ToDictionaryAsync(x => x.LocationId, x => x.LocationCode);
        return new
        {
            rows = rows.Select(x => new
            {
                x.RemnantId, x.RemnantCode, x.MaterialCode, x.MaterialName, x.Spec, x.Unit,
                x.Quantity, x.ReservedQty,
                freeQty = x.Quantity - x.ReservedQty,
                x.WarehouseId, x.LocationId,
                locationCode = locs.GetValueOrDefault(x.LocationId),
                x.SourceReturnNo, x.Status, x.CreatedAt, x.UpdatedAt,
            }),
            total = rows.Count,
        };
    }

    public async Task<WmsRemnant?> GetAsync(long remnantId) =>
        await db.Remnants.FirstOrDefaultAsync(x => x.RemnantId == remnantId);

    /// <summary>手工赋码（车间直接送回边角余料，不经退料单）。</summary>
    public async Task<(WmsRemnant? Remnant, string? Error)> CreateAsync(CreateRemnantRequest req, long userId)
    {
        if (req.Quantity <= 0) return (null, "余料数量必须大于 0");
        var code = req.MaterialCode?.Trim() ?? "";
        var mat = DemoCompanyProfile.Materials.FirstOrDefault(m => m.Code == code);
        if (mat.Code is null) return (null, $"物料 {code} 不在契约物料清单");
        var warehouse = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseId == req.WarehouseId);
        if (warehouse is null) return (null, "仓库不存在");

        var locCode = string.IsNullOrWhiteSpace(req.LocationCode)
            ? DemoCompanyProfile.ProductionWarehouse.RemnantLocation
            : req.LocationCode.Trim();
        var loc = await db.Locations.FirstOrDefaultAsync(x =>
            x.WarehouseId == req.WarehouseId && x.LocationCode == locCode);
        if (loc is null) return (null, $"余料货位 {locCode} 不存在");

        var count = await db.Remnants.CountAsync();
        string remnantCode;
        while (true)
        {
            count++;
            remnantCode = $"RM-EY-{count:D6}";
            if (!await db.Remnants.AnyAsync(x => x.RemnantCode == remnantCode)) break;
        }

        var remnant = new WmsRemnant
        {
            RemnantCode = remnantCode,
            MaterialCode = code,
            MaterialName = mat.Name ?? code,
            Spec = req.Spec,
            Unit = mat.Unit,
            Quantity = req.Quantity,
            ReservedQty = 0,
            WarehouseId = req.WarehouseId,
            LocationId = loc.LocationId,
            SourceReturnNo = req.SourceReturnNo,
            Status = "in_stock",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        db.Remnants.Add(remnant);
        await db.SaveChangesAsync();
        return (remnant, null);
    }
}

public sealed record CreateRemnantRequest(
    long WarehouseId, string MaterialCode, decimal Quantity,
    string? Spec = null, string? LocationCode = null, string? SourceReturnNo = null);