using Microsoft.EntityFrameworkCore;
using OctopusRetail.Api.Dtos;
using OctopusRetail.Api.Multitenancy;
using OctopusRetail.Api.Persistence;

namespace OctopusRetail.Api.Services;

/// <summary>商城业务异常（映射到 HTTP 400）。</summary>
public class MallException(string message) : Exception(message);

/// <summary>
/// To-C 商城编排：自主添加商品（本地库存）、PLM 选品（WMS 增量冻结）、查询、改量、下架。
/// 租户隔离来自 RetailDbContext 全局过滤器（fail-closed），本服务不手写 where TenantId。
/// </summary>
public class MallService(
    RetailDbContext db,
    ITenantContext tenant,
    CurrentUser user,
    PlmClient plm,
    WmsClient wms,
    ILogger<MallService> logger)
{
    private string Tenant => tenant.TenantId ?? throw new InvalidOperationException("缺少租户上下文");
    private string Sub => user.Sub;
    private static DateTime Now => DateTime.UtcNow;

    // ── 查询 ──────────────────────────────────────────────
    public async Task<List<MallProductResponse>> ListProductsAsync(CancellationToken ct = default)
        => (await db.MallProducts.Include(x => x.Stock)
                .OrderByDescending(x => x.CreatedAt).ToListAsync(ct))
            .Select(Map).ToList();

    public async Task<List<MallProductResponse>> ListCatalogAsync(CancellationToken ct = default)
        => (await db.MallProducts.Include(x => x.Stock)
                .Where(x => x.Status == "listed")
                .OrderByDescending(x => x.CreatedAt).ToListAsync(ct))
            .Select(Map).ToList();

    public async Task<MallProductResponse?> GetProductAsync(long id, bool listedOnly, CancellationToken ct = default)
    {
        var q = db.MallProducts.Include(x => x.Stock).Where(x => x.Id == id);
        if (listedOnly) q = q.Where(x => x.Status == "listed");
        var p = await q.FirstOrDefaultAsync(ct);
        return p is null ? null : Map(p);
    }

    // ── 自主添加（本地库存，不碰 WMS）─────────────────────
    public async Task<RetailMallProduct> AddSelfAsync(CreateSelfProductRequest req, CancellationToken ct = default)
    {
        var name = (req.Name ?? string.Empty).Trim();
        if (name.Length == 0) throw new MallException("商品名不能为空");
        if (req.AvailableQty < 0) throw new MallException("库存不能为负");

        var p = new RetailMallProduct
        {
            TenantId = Tenant, SourceType = "self", Name = name,
            Description = req.Description, MainImage = req.MainImage, Price = req.Price,
            Status = "listed", CreatedBy = Sub, CreatedAt = Now, UpdatedAt = Now,
        };
        db.MallProducts.Add(p);
        await db.SaveChangesAsync(ct);

        db.MallStocks.Add(new RetailMallStock
        {
            TenantId = Tenant, MallProductId = p.Id,
            AvailableQty = req.AvailableQty, LockedQty = req.AvailableQty, UpdatedAt = Now,
        });
        await db.SaveChangesAsync(ct);
        return p;
    }

    // ── 从 PLM 选品 + 锁 WMS 库存上架（先冻结、成功才落库）──
    public async Task<RetailMallProduct> ListFromPlmAsync(ListFromPlmRequest req, CancellationToken ct = default)
    {
        if (req.LockQty <= 0) throw new MallException("锁定库存必须大于 0");

        // 幂等：同租户同 PlmSkuId 已上架则直接返回；若历史数据缺主图（早期版本没存），顺手补上
        var existing = await db.MallProducts.FirstOrDefaultAsync(x => x.PlmSkuId == req.PlmSkuId, ct);
        if (existing != null)
        {
            if (string.IsNullOrEmpty(existing.MainImage))
            {
                var plm0 = await plm.GetProductAsync(req.PlmProductId, ct);
                if (plm0 != null)
                {
                    if (!string.IsNullOrEmpty(plm0.MainImage)) existing.MainImage = plm0.MainImage;
                    if (string.IsNullOrEmpty(existing.Description)) existing.Description = plm0.Description;
                    existing.UpdatedAt = Now;
                    await db.SaveChangesAsync(ct);
                }
            }
            return existing;
        }

        var product = await plm.GetProductAsync(req.PlmProductId, ct)
            ?? throw new MallException("PLM 商品不存在或不可达");
        var sku = product.Skus.FirstOrDefault(s => s.SkuId == req.PlmSkuId)
            ?? throw new MallException("PLM SKU 不存在");

        var rows = await wms.GetRowsByProductAsync(req.PlmProductId, ct);
        var candidates = rows.Where(r => r.ProductCode == sku.SkuCode).ToList();
        if (candidates.Count == 0) throw new MallException("WMS 无该 SKU 库存");
        var row = candidates.FirstOrDefault(r => r.AvailableQuantity >= req.LockQty)
            ?? throw new MallException("库存不足");

        var frozen = await wms.FreezeDeltaAsync(row.InventoryId, req.LockQty, ct);
        if (frozen == null) throw new MallException("库存不足（冻结失败）");   // 失败不落库

        var p = new RetailMallProduct
        {
            TenantId = Tenant, SourceType = "plm",
            PlmProductId = req.PlmProductId, PlmSkuId = req.PlmSkuId,
            Name = string.IsNullOrWhiteSpace(req.Name) ? sku.SkuCode : req.Name!.Trim(),
            MainImage = product.MainImage, Description = product.Description,
            Price = req.Price, Barcode = sku.Barcode, CostPrice = sku.CostPrice,
            Status = "listed", CreatedBy = Sub, CreatedAt = Now, UpdatedAt = Now,
        };
        db.MallProducts.Add(p);
        await db.SaveChangesAsync(ct);

        db.MallStocks.Add(new RetailMallStock
        {
            TenantId = Tenant, MallProductId = p.Id,
            WmsInventoryId = row.InventoryId, ProductCode = row.ProductCode,
            AvailableQty = req.LockQty, LockedQty = req.LockQty, UpdatedAt = Now,
        });
        await db.SaveChangesAsync(ct);
        return p;
    }

    // ── 改价 / 资料 ───────────────────────────────────────
    public async Task UpdateProductAsync(long id, UpdateProductRequest req, CancellationToken ct = default)
    {
        var p = await db.MallProducts.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new MallException("商品不存在");
        if (!string.IsNullOrWhiteSpace(req.Name)) p.Name = req.Name.Trim();
        if (req.Price is decimal price)
        {
            if (price < 0) throw new MallException("价格不能为负");
            p.Price = price;
        }
        if (req.Description is not null) p.Description = req.Description;
        if (req.MainImage is not null) p.MainImage = req.MainImage;
        p.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
    }

    // ── 改可售量（self 直接改；plm 增量冻结/释放）─────────
    public async Task UpdateStockAsync(long id, UpdateStockRequest req, CancellationToken ct = default)
    {
        if (req.AvailableQty < 0) throw new MallException("库存不能为负");
        var p = await db.MallProducts.Include(x => x.Stock).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new MallException("商品不存在");
        var stock = p.Stock ?? throw new MallException("库存记录缺失");

        if (p.SourceType == "plm" && stock.WmsInventoryId is long invId)
        {
            var delta = req.AvailableQty - stock.LockedQty;
            if (delta != 0)
            {
                var frozen = await wms.FreezeDeltaAsync(invId, delta, ct);
                if (frozen == null) throw new MallException("库存不足或超界");
            }
            stock.LockedQty = req.AvailableQty;
        }
        stock.AvailableQty = req.AvailableQty;
        stock.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
    }

    // ── 下架（plm 释放 WMS 冻结；释放失败仅告警，仍下架）──
    public async Task OfflineAsync(long id, CancellationToken ct = default)
    {
        var p = await db.MallProducts.Include(x => x.Stock).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new MallException("商品不存在");
        var stock = p.Stock;

        if (p.SourceType == "plm" && stock?.WmsInventoryId is long invId && stock.LockedQty > 0)
        {
            var freed = await wms.FreezeDeltaAsync(invId, -stock.LockedQty, ct);
            if (freed == null)
                logger.LogWarning("商城下架释放 WMS 冻结失败：MallProductId={Id} InventoryId={Inv} Qty={Qty}",
                    id, invId, stock.LockedQty);   // 降级：不阻塞下架
        }

        p.Status = "offline";
        p.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
    }

    // ── PLM 选品搜索 / 详情（供前端搜索选品）──────────────
    public async Task<PlmSearchData> SearchPlmAsync(string? keyword, int page, int size, CancellationToken ct = default)
        => await plm.SearchProductsAsync(keyword, page, size, ct);

    /// <summary>取 PLM 商品详情，并把 WMS 各 SKU 的可用量并入（供选品时展示）。</summary>
    public async Task<PlmSelectionResponse?> GetPlmSelectionAsync(long plmProductId, CancellationToken ct = default)
    {
        var product = await plm.GetProductAsync(plmProductId, ct);
        if (product == null) return null;

        var rows = await wms.GetRowsByProductAsync(plmProductId, ct);
        var available = rows
            .Where(r => !string.IsNullOrEmpty(r.ProductCode))
            .GroupBy(r => r.ProductCode!)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.AvailableQuantity));

        return new PlmSelectionResponse
        {
            ProductId = product.ProductId,
            ProductName = product.ProductName,
            MainImage = product.MainImage,
            Skus = product.Skus.Select(s => new PlmSelectionSku
            {
                SkuId = s.SkuId,
                SkuCode = s.SkuCode,
                Barcode = s.Barcode,
                Price = s.Price,
                CostPrice = s.CostPrice,
                Available = available.TryGetValue(s.SkuCode, out var a) ? a : 0m,
            }).ToList(),
        };
    }

    private static MallProductResponse Map(RetailMallProduct p) => new()
    {
        Id = p.Id,
        SourceType = p.SourceType,
        Name = p.Name,
        MainImage = p.MainImage,
        Price = p.Price,
        Status = p.Status,
        AvailableQty = p.Stock?.AvailableQty ?? 0m,
        LockedQty = p.Stock?.LockedQty ?? 0m,
        PlmSkuCode = p.Stock?.ProductCode,
    };
}