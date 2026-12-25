using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public class WarehouseService(WmsDbContext db)
{
    /// <summary>
    /// 能力目录（阶段 1）：暴露能力项白名单、仓型→能力映射、补货目标仓优先级。
    /// 供前端展示「仓型具备哪些能力」，避免在 UI 侧硬编码能力逻辑（单一真相源在后端）。
    /// </summary>
    public object GetCapabilityCatalog()
    {
        var byType = WarehouseTypes.All
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                t => t,
                t => WarehouseCapabilities.CapabilitiesOf(t).OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList());
        return new
        {
            capabilities = WarehouseCapabilities.All.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList(),
            byType,
            replenishmentTargetPriority = WarehouseCapabilities.ReplenishmentTargetPriority(),
        };
    }

    public async Task<object> GetListAsync(string? keyword, string? status, string? warehouseType, string? countryCode, string? rules = null)
    {
        var q = db.Warehouses.AsQueryable();
        if (!string.IsNullOrWhiteSpace(keyword))
            q = q.Where(x => x.WarehouseName.Contains(keyword) || x.WarehouseCode.Contains(keyword));
        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(x => x.Status == status);
        // CB-01：按仓类型 / 国家筛选（仓类型规范化，大小写不敏感）
        if (!string.IsNullOrWhiteSpace(warehouseType))
        {
            var type = WarehouseTypes.Normalize(warehouseType);
            q = q.Where(x => x.WarehouseType == type);
        }
        if (!string.IsNullOrWhiteSpace(countryCode))
            q = q.Where(x => x.CountryCode == countryCode);

        q = WmsFilterSpecs.Apply(q, rules);
        var list = await q.OrderBy(x => x.WarehouseCode).ToListAsync();
        return new { rows = list, total = list.Count };
    }

    public async Task<WmsWarehouse?> GetByIdAsync(long id) =>
        await db.Warehouses.Include(x => x.Locations).FirstOrDefaultAsync(x => x.WarehouseId == id);

    public async Task<(WmsWarehouse? Warehouse, string? Error)> CreateAsync(WmsWarehouse w)
    {
        // 仓类型统一规范化 + 白名单校验（新增仓型只改 WarehouseTypes，不改本逻辑）
        var type = WarehouseTypes.Normalize(w.WarehouseType);
        if (!WarehouseTypes.IsValid(type))
            return (null, $"非法仓类型：{w.WarehouseType}。合法值：{string.Join(", ", WarehouseTypes.All)}");
        w.WarehouseType = type;

        w.WarehouseCode = $"WH-{Guid.NewGuid().ToString("N")[..6].ToUpper()}";
        w.CreatedAt = DateTime.UtcNow;
        // 跨境字段默认值，避免前端不传时落库空串
        if (string.IsNullOrWhiteSpace(w.CountryCode)) w.CountryCode = "CN";
        if (string.IsNullOrWhiteSpace(w.CurrencyCode)) w.CurrencyCode = "CNY";
        db.Warehouses.Add(w);
        await db.SaveChangesAsync();
        return (w, null);
    }

    public async Task<(WmsWarehouse? Warehouse, string? Error)> UpdateAsync(WmsWarehouse req)
    {
        var w = await db.Warehouses.FindAsync(req.WarehouseId);
        if (w is null) return (null, null);
        // CB-01：仓类型白名单校验（先校验再改字段，失败不污染追踪实体）
        string? type = null;
        if (!string.IsNullOrWhiteSpace(req.WarehouseType))
        {
            type = WarehouseTypes.Normalize(req.WarehouseType);
            if (!WarehouseTypes.IsValid(type))
                return (null, $"非法仓类型：{req.WarehouseType}。合法值：{string.Join(", ", WarehouseTypes.All)}");
        }
        w.WarehouseName = req.WarehouseName;
        w.Address = req.Address;
        w.Manager = req.Manager;
        w.Phone = req.Phone;
        w.Status = req.Status;
        w.Remark = req.Remark;
        // CB-01：跨境字段（未传时保留原值，避免误清空）
        if (type is not null) w.WarehouseType = type;
        if (!string.IsNullOrWhiteSpace(req.CountryCode)) w.CountryCode = req.CountryCode;
        if (!string.IsNullOrWhiteSpace(req.CurrencyCode)) w.CurrencyCode = req.CurrencyCode;
        if (req.TimeZone is not null) w.TimeZone = req.TimeZone;
        if (req.CustomsRegime is not null) w.CustomsRegime = req.CustomsRegime;
        if (req.EoriNo is not null) w.EoriNo = req.EoriNo;
        if (req.VatNo is not null) w.VatNo = req.VatNo;
        await db.SaveChangesAsync();
        return (w, null);
    }

    public async Task<bool> DeleteAsync(long id)
    {
        var w = await db.Warehouses.FindAsync(id);
        if (w is null) return false;
        db.Warehouses.Remove(w);
        await db.SaveChangesAsync();
        return true;
    }
}
