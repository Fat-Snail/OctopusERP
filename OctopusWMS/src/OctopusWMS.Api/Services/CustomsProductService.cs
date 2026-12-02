using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>CB-02 商品跨境档案：报关申报要素维护 + 跨境下单前的档案完整性校验。</summary>
public class CustomsProductService(WmsDbContext db)
{
    public async Task<object> GetListAsync(string? keyword)
    {
        var q = db.CustomsProducts.AsQueryable();
        if (!string.IsNullOrWhiteSpace(keyword))
            q = q.Where(x => x.ProductName.Contains(keyword)
                          || x.HsCode.Contains(keyword)
                          || x.DeclareNameZh.Contains(keyword));
        var list = await q.OrderBy(x => x.PlmProductId).ToListAsync();
        return new { rows = list, total = list.Count };
    }

    public async Task<WmsCustomsProduct?> GetByProductAsync(long plmProductId) =>
        await db.CustomsProducts.FirstOrDefaultAsync(x => x.PlmProductId == plmProductId);

    /// <summary>跨境电商下单/出库前的申报要素校验，返回缺失原因列表。</summary>
    public async Task<List<string>> ValidateAsync(IEnumerable<long> plmProductIds)
    {
        var ids = plmProductIds.Where(x => x > 0).Distinct().ToList();
        var found = await db.CustomsProducts.Where(x => ids.Contains(x.PlmProductId))
            .ToDictionaryAsync(x => x.PlmProductId);
        var errors = new List<string>();
        foreach (var id in ids)
        {
            if (!found.TryGetValue(id, out var p))
            {
                errors.Add($"PLM 商品 {id} 缺少跨境申报档案");
                continue;
            }
            if (string.IsNullOrWhiteSpace(p.HsCode)) errors.Add($"PLM 商品 {id} 缺少 HS Code");
            if (string.IsNullOrWhiteSpace(p.DeclareNameEn)) errors.Add($"PLM 商品 {id} 缺少英文申报品名");
            if (p.DeclareValue <= 0) errors.Add($"PLM 商品 {id} 申报价值必须大于 0");
            if (p.GrossWeight <= 0) errors.Add($"PLM 商品 {id} 毛重必须大于 0");
        }
        return errors;
    }

    public async Task<WmsCustomsProduct?> UpsertAsync(WmsCustomsProduct req)
    {
        if (req.PlmProductId <= 0) return null;
        var existing = await db.CustomsProducts.FirstOrDefaultAsync(x => x.PlmProductId == req.PlmProductId);
        if (existing is null)
        {
            req.CustomsProductId = 0;
            req.UpdatedAt = DateTime.UtcNow;
            db.CustomsProducts.Add(req);
        }
        else
        {
            existing.ProductName = req.ProductName;
            existing.HsCode = req.HsCode;
            existing.DeclareNameZh = req.DeclareNameZh;
            existing.DeclareNameEn = req.DeclareNameEn;
            existing.Material = req.Material;
            existing.Usage = req.Usage;
            existing.OriginCountry = req.OriginCountry;
            existing.DeclareValue = req.DeclareValue;
            existing.GrossWeight = req.GrossWeight;
            existing.NetWeight = req.NetWeight;
            existing.Length = req.Length;
            existing.Width = req.Width;
            existing.Height = req.Height;
            existing.BatteryFlag = req.BatteryFlag;
            existing.HazardousFlag = req.HazardousFlag;
            existing.CertificationJson = req.CertificationJson;
            existing.UpdatedAt = DateTime.UtcNow;
            req = existing;
        }
        await db.SaveChangesAsync();
        return req;
    }

    public async Task<bool> DeleteAsync(long id)
    {
        var p = await db.CustomsProducts.FindAsync(id);
        if (p is null) return false;
        db.CustomsProducts.Remove(p);
        await db.SaveChangesAsync();
        return true;
    }
}
