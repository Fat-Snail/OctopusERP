using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public record PlatformSkuLine(string PlatformSku, decimal Quantity, string? ShopId = null);
public record ResolvedSkuLine(string PlatformSku, string Sku, decimal Quantity, int BundleQty);
public record SkuExpandResult(List<ResolvedSkuLine> Lines, List<string> Unresolved);

/// <summary>CB-03 平台 SKU 映射：平台编码 ↔ 本库 SKU，拉单解析与套装展开。</summary>
public class SkuMappingService(WmsDbContext db)
{
    public async Task<object> GetListAsync(string? platform, string? keyword)
    {
        var q = db.SkuMappings.AsQueryable();
        if (!string.IsNullOrWhiteSpace(platform))
            q = q.Where(x => x.Platform == platform.Trim().ToUpperInvariant());
        if (!string.IsNullOrWhiteSpace(keyword))
            q = q.Where(x => x.PlatformSku.Contains(keyword) || x.Sku.Contains(keyword)
                          || (x.Asin != null && x.Asin.Contains(keyword))
                          || (x.Msku != null && x.Msku.Contains(keyword)));
        var list = await q.OrderBy(x => x.Platform).ThenBy(x => x.PlatformSku).ToListAsync();
        return new { rows = list, total = list.Count };
    }

    /// <summary>按平台 SKU 解析本库 SKU；店铺专属映射优先，全店通用映射兜底。</summary>
    public async Task<WmsSkuMapping?> ResolveAsync(string platform, string platformSku, string? shopId)
    {
        var p = platform.Trim().ToUpperInvariant();
        var q = db.SkuMappings.Where(x => x.Platform == p && x.PlatformSku == platformSku);
        if (!string.IsNullOrWhiteSpace(shopId))
        {
            var exact = await q.FirstOrDefaultAsync(x => x.ShopId == shopId);
            if (exact is not null) return exact;
        }
        return await q.FirstOrDefaultAsync(x => x.ShopId == "");
    }

    /// <summary>批量解析并把套装数量展开为本库 SKU 数量；未匹配项单独返回。</summary>
    public async Task<SkuExpandResult> ExpandAsync(string platform, IEnumerable<PlatformSkuLine> lines)
    {
        var all = await db.SkuMappings.Where(x => x.Platform == platform.Trim().ToUpperInvariant()).ToListAsync();
        var resolved = new List<ResolvedSkuLine>();
        var unresolved = new List<string>();
        foreach (var line in lines)
        {
            WmsSkuMapping? m = null;
            if (!string.IsNullOrWhiteSpace(line.ShopId))
                m = all.FirstOrDefault(x => x.PlatformSku == line.PlatformSku && x.ShopId == line.ShopId);
            m ??= all.FirstOrDefault(x => x.PlatformSku == line.PlatformSku && x.ShopId == "");
            if (m is null)
            {
                unresolved.Add(line.PlatformSku);
                continue;
            }
            resolved.Add(new ResolvedSkuLine(line.PlatformSku, m.Sku, line.Quantity * m.BundleQty, m.BundleQty));
        }
        return new SkuExpandResult(resolved, unresolved);
    }

    public async Task<WmsSkuMapping?> UpsertAsync(WmsSkuMapping req)
    {
        req.Platform = (req.Platform ?? "").Trim().ToUpperInvariant();
        req.ShopId = (req.ShopId ?? "").Trim();
        req.PlatformSku = (req.PlatformSku ?? "").Trim();
        req.Sku = (req.Sku ?? "").Trim();
        if (req.Platform.Length == 0 || req.PlatformSku.Length == 0 || req.Sku.Length == 0) return null;
        if (req.BundleQty < 1) req.BundleQty = 1;

        var existing = await db.SkuMappings.FirstOrDefaultAsync(x =>
            x.Platform == req.Platform && x.ShopId == req.ShopId && x.PlatformSku == req.PlatformSku);
        if (existing is null)
        {
            req.MappingId = 0;
            req.UpdatedAt = DateTime.UtcNow;
            db.SkuMappings.Add(req);
        }
        else
        {
            existing.Msku = req.Msku;
            existing.Fnsku = req.Fnsku;
            existing.Asin = req.Asin;
            existing.Sku = req.Sku;
            existing.BarcodeType = req.BarcodeType;
            existing.Barcode = req.Barcode;
            existing.BundleQty = req.BundleQty;
            existing.UpdatedAt = DateTime.UtcNow;
            req = existing;
        }
        await db.SaveChangesAsync();
        return req;
    }

    public async Task<bool> DeleteAsync(long id)
    {
        var m = await db.SkuMappings.FindAsync(id);
        if (m is null) return false;
        db.SkuMappings.Remove(m);
        await db.SaveChangesAsync();
        return true;
    }
}
