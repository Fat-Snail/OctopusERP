using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Services;

/// <summary>
/// 齐套 BOM 查询（只读）：供 WMS 在硬编码演示档案未命中时（如独立站导入商品）
/// 通过内部接口取成品 BOM 明细。解析顺序：
///   1. 产品编码直接命中 mes_product.ProductCode；
///   2. 作为 BOM 组件命中 mes_bom_item.MaterialCode（导入商品：每个 SPU 的 BOM 由其 SKU 组成）；
///   3. 都未命中 → Found=false（无 BOM，不报错）。
/// </summary>
public class KittingBomQueryService(MesDbContext db)
{
    public sealed record BomLine(string MaterialCode, string MaterialName, decimal Quantity, decimal LossRate);

    public sealed record BomLookupResult(string SkuCode, bool Found, string? BomCode, string? ProductCode, IReadOnlyList<BomLine> Lines);

    public async Task<BomLookupResult> QueryAsync(string skuCode)
    {
        var sku = (skuCode ?? string.Empty).Trim();
        if (sku.Length == 0) return new(sku, false, null, null, []);

        var productIds = await ResolveCandidateProductIdsAsync(sku);
        if (productIds.Count == 0) return new(sku, false, null, null, []);

        var bom = await db.Boms.AsNoTracking()
            .Include(b => b.Items)
            .Where(b => productIds.Contains(b.ProductId) && b.Status == "active")
            .OrderBy(b => b.ProductId).ThenByDescending(b => b.BomId)
            .FirstOrDefaultAsync();
        if (bom is null || bom.Items.Count == 0) return new(sku, false, null, null, []);

        var productCode = await db.Products.AsNoTracking()
            .Where(p => p.ProductId == bom.ProductId)
            .Select(p => p.ProductCode).FirstOrDefaultAsync();

        var lines = bom.Items
            .OrderBy(i => i.LineNo)
            .Select(i => new BomLine(i.MaterialCode, i.MaterialName, i.Quantity, i.LossRate))
            .ToList();
        return new(sku, true, bom.BomCode, productCode, lines);
    }

    /// <summary>按 SKU 反查候选成品 Id：演示档案命中即权威返回（避免命中同编码的旧 P12 产品）；</summary>
    /// <remarks>未命中时回退数据库：产品编码直接命中 + BOM 组件反查（覆盖独立站导入商品）。</remarks>
    public async Task<List<long>> ResolveCandidateProductIdsAsync(string skuCode)
    {
        var sku = (skuCode ?? string.Empty).Trim();
        if (sku.Length == 0) return [];

        var demoId = DemoCompanyProfile.ProductIdFor(sku);
        if (demoId != 0) return [demoId];

        var ids = await db.Products.AsNoTracking()
            .Where(p => p.ProductCode == sku)
            .Select(p => p.ProductId).ToListAsync();
        var viaBom = await db.BomItems.AsNoTracking()
            .Where(i => i.MaterialCode == sku)
            .Join(db.Boms.AsNoTracking(), i => i.BomId, b => b.BomId, (i, b) => b.ProductId)
            .Distinct()
            .ToListAsync();
        foreach (var id in viaBom)
            if (!ids.Contains(id)) ids.Add(id);
        return ids;
    }
}
