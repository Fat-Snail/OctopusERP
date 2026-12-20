using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Services;

/// <summary>
/// 成本核算查询与重算（docs/plans/FIN_SYSTEM_PLAN.md 第 5 节）。
/// 卷积口径唯一来自契约 ProductStandardCost()，本服务不重复实现算法。
/// </summary>
public class CostService(FinDbContext db)
{
    public async Task<List<CostObjectDto>> GetObjectsAsync()
    {
        return await db.CostObjects
            .OrderBy(o => o.ObjectCode)
            .Select(o => new CostObjectDto
            {
                ObjectId = o.ObjectId,
                ObjectCode = o.ObjectCode,
                ObjectName = o.ObjectName,
                ObjectType = o.ObjectType,
                Status = o.Status,
            })
            .ToListAsync();
    }

    /// <summary>产品成本列表，附带售价与毛利率（售价取自契约产品主数据）。</summary>
    public async Task<List<ProductCostDto>> GetProductCostsAsync()
    {
        var costs = await db.ProductCosts
            .Include(c => c.CostObject)
            .Where(c => c.Status == "active")
            .OrderBy(c => c.ObjectId)
            .ToListAsync();

        return costs.Select(c =>
        {
            var product = DemoCompanyProfile.Products
                .FirstOrDefault(p => p.SkuCode == c.CostObject!.ObjectCode);
            var price = product.SkuCode == null ? 0m : product.Price;
            return new ProductCostDto
            {
                CostId = c.CostId,
                ObjectId = c.ObjectId,
                ObjectCode = c.CostObject?.ObjectCode ?? string.Empty,
                ObjectName = c.CostObject?.ObjectName ?? string.Empty,
                Version = c.Version,
                MaterialCost = c.MaterialCost,
                LaborCost = c.LaborCost,
                OverheadCost = c.OverheadCost,
                TotalCost = c.TotalCost,
                Price = price,
                GrossMargin = price == 0 ? 0 : Math.Round((price - c.TotalCost) / price * 100m, 2),
            };
        }).ToList();
    }

    /// <summary>成本项目明细（可追溯到 BOM 物料与工序）。</summary>
    public async Task<List<CostComponentDto>> GetComponentsAsync(long costId)
    {
        return await db.CostComponents
            .Where(c => c.CostId == costId)
            .OrderBy(c => c.CostElement).ThenBy(c => c.RefCode)
            .Select(c => new CostComponentDto
            {
                ComponentId = c.ComponentId,
                CostElement = c.CostElement,
                RefCode = c.RefCode,
                RefName = c.RefName,
                Quantity = c.Quantity,
                UnitPrice = c.UnitPrice,
                Amount = c.Amount,
            })
            .ToListAsync();
    }

    /// <summary>
    /// 按契约口径重算产品成本（材料/人工/制费/合计）。幂等：数值一致则不写库。
    /// 用于 BOM 或采购价变更后刷新成本。
    /// </summary>
    public async Task<(int Updated, string? Error)> RecalculateAsync()
    {
        var costs = await db.ProductCosts
            .Include(c => c.CostObject)
            .Where(c => c.Status == "active")
            .ToListAsync();

        var updated = 0;
        foreach (var c in costs)
        {
            var sku = c.CostObject?.ObjectCode;
            if (string.IsNullOrEmpty(sku)) continue;

            var (material, labor, overhead, total) = DemoCompanyProfile.ProductStandardCost(sku);
            if (c.MaterialCost == material && c.LaborCost == labor &&
                c.OverheadCost == overhead && c.TotalCost == total)
                continue;

            c.MaterialCost = material;
            c.LaborCost = labor;
            c.OverheadCost = overhead;
            c.TotalCost = total;
            updated++;
        }

        if (updated > 0) await db.SaveChangesAsync();
        return (updated, null);
    }
}

// ============ DTOs ============

public class CostObjectDto
{
    public long ObjectId { get; set; }
    public string ObjectCode { get; set; } = string.Empty;
    public string ObjectName { get; set; } = string.Empty;
    public string ObjectType { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
}

public class ProductCostDto
{
    public long CostId { get; set; }
    public long ObjectId { get; set; }
    public string ObjectCode { get; set; } = string.Empty;
    public string ObjectName { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public decimal MaterialCost { get; set; }
    public decimal LaborCost { get; set; }
    public decimal OverheadCost { get; set; }
    public decimal TotalCost { get; set; }
    public decimal Price { get; set; }
    public decimal GrossMargin { get; set; }
}

public class CostComponentDto
{
    public long ComponentId { get; set; }
    public string CostElement { get; set; } = string.Empty;
    public string RefCode { get; set; } = string.Empty;
    public string RefName { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
}
