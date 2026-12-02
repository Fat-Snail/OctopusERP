using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public class WarehouseService(WmsDbContext db)
{
    public async Task<object> GetListAsync(string? keyword, string? status, string? warehouseType, string? countryCode)
    {
        var q = db.Warehouses.AsQueryable();
        if (!string.IsNullOrWhiteSpace(keyword))
            q = q.Where(x => x.WarehouseName.Contains(keyword) || x.WarehouseCode.Contains(keyword));
        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(x => x.Status == status);
        // CB-01：按仓类型 / 国家筛选
        if (!string.IsNullOrWhiteSpace(warehouseType))
            q = q.Where(x => x.WarehouseType == warehouseType);
        if (!string.IsNullOrWhiteSpace(countryCode))
            q = q.Where(x => x.CountryCode == countryCode);

        var list = await q.OrderBy(x => x.WarehouseCode).ToListAsync();
        return new { rows = list, total = list.Count };
    }

    public async Task<WmsWarehouse?> GetByIdAsync(long id) =>
        await db.Warehouses.Include(x => x.Locations).FirstOrDefaultAsync(x => x.WarehouseId == id);

    public async Task<WmsWarehouse> CreateAsync(WmsWarehouse w)
    {
        w.WarehouseCode = $"WH-{Guid.NewGuid().ToString("N")[..6].ToUpper()}";
        w.CreatedAt = DateTime.UtcNow;
        // 跨境字段默认值，避免前端不传时落库空串
        if (string.IsNullOrWhiteSpace(w.WarehouseType)) w.WarehouseType = "domestic";
        if (string.IsNullOrWhiteSpace(w.CountryCode)) w.CountryCode = "CN";
        if (string.IsNullOrWhiteSpace(w.CurrencyCode)) w.CurrencyCode = "CNY";
        db.Warehouses.Add(w);
        await db.SaveChangesAsync();
        return w;
    }

    public async Task<WmsWarehouse?> UpdateAsync(WmsWarehouse req)
    {
        var w = await db.Warehouses.FindAsync(req.WarehouseId);
        if (w is null) return null;
        w.WarehouseName = req.WarehouseName;
        w.Address = req.Address;
        w.Manager = req.Manager;
        w.Phone = req.Phone;
        w.Status = req.Status;
        w.Remark = req.Remark;
        // CB-01：跨境字段（未传时保留原值，避免误清空）
        if (!string.IsNullOrWhiteSpace(req.WarehouseType)) w.WarehouseType = req.WarehouseType;
        if (!string.IsNullOrWhiteSpace(req.CountryCode)) w.CountryCode = req.CountryCode;
        if (!string.IsNullOrWhiteSpace(req.CurrencyCode)) w.CurrencyCode = req.CurrencyCode;
        if (req.TimeZone is not null) w.TimeZone = req.TimeZone;
        if (req.CustomsRegime is not null) w.CustomsRegime = req.CustomsRegime;
        if (req.EoriNo is not null) w.EoriNo = req.EoriNo;
        if (req.VatNo is not null) w.VatNo = req.VatNo;
        await db.SaveChangesAsync();
        return w;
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
