using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// 物料齐套（只读）：按订单行 SKU × 数量，用契约 BOM 卷积算毛需求，
/// 比对 WMS 可用库存（Quantity − LockedQuantity，仅质量可用 + 完税可售），输出齐套率 + 缺料清单。
///
/// 设计约束（对齐 docs/plans/SALES_WORKBENCH_PLAN.md 4.2 / 7.1）：
/// - 不落中间表，实时计算；不建 MRP、不下推采购/工单；
/// - 物料编码以 WmsInventory.ProductCode = MAT-EY-xxx 为权威；存量库未回填时兼容 Spec 前缀兜底；
/// - 齐套口径 = 满足物料项数 / BOM 物料项数（项数口径，简单可解释）；BOM 来自单一真相源 DemoCompanyProfile。
/// </summary>
public class KittingService(WmsDbContext db)
{
    /// <summary>单物料齐套明细。</summary>
    public sealed record MaterialLine(
        string MaterialCode,
        string MaterialName,
        string Unit,
        decimal Required,
        decimal Available,
        decimal Shortage,
        bool Satisfied);

    /// <summary>齐套结果：齐套率 + 明细（含缺料清单）。</summary>
    public sealed record KittingResult(
        string SkuCode,
        decimal Quantity,
        string KittingRateRule,
        int TotalLines,
        int SatisfiedLines,
        decimal Rate,
        bool Complete,
        IReadOnlyList<MaterialLine> Lines)
    {
        /// <summary>缺料清单（Shortage &gt; 0），供工作台/履约卡片直接展示。</summary>
        public IReadOnlyList<MaterialLine> Shortages => Lines.Where(x => x.Shortage > 0).ToList();
    }

    /// <summary>按 SKU + 数量计算齐套；无 BOM 定义返回 totalLines=0 的空结果（不报错，便于跨系统降级）。</summary>
    public async Task<KittingResult> ComputeAsync(string skuCode, decimal quantity)
    {
        var sku = (skuCode ?? string.Empty).Trim();
        var mfg = Array.Find(DemoCompanyProfile.Manufacturing, x => x.SkuCode == sku);
        if (mfg is null || mfg.Lines.Length == 0)
            return new KittingResult(sku, quantity, "satisfied_lines/total_lines", 0, 0, 0m, true, []);

        // 一次查出全部物料的可用库存，避免逐物料 N+1。
        // 权威按 ProductCode；存量库未回填 ProductCode 的行按 Spec 前缀（"MAT-EY-xxx · ..."）兜底。
        var materialCodes = mfg.Lines.Select(l => l.MaterialCode).Distinct().ToArray();
        var invs = await db.Inventories.AsNoTracking()
            .Where(x => (x.ProductCode != null && materialCodes.Contains(x.ProductCode))
                        || (x.ProductCode == null && x.Spec != null && materialCodes.Any(c => x.Spec.StartsWith(c))))
            .ToListAsync();

        // 仅质量可用 + 非保税计入齐套；待检/不良/退货/在制/保税一律不计。
        // 普通仓 CustomsStatus=none 也算可用（非跨境仓无海关监管），排除 bonded 即可。
        var usable = invs
            .Where(x => StockStatuses.Normalize(x.StockStatus) == StockStatuses.Available
                        && CustomsStatuses.Normalize(x.CustomsStatus) != CustomsStatuses.Bonded)
            .GroupBy(x => ResolveCode(x))
            .ToDictionary(g => g.Key, g => g.Sum(x => Math.Max(0m, x.Quantity - x.LockedQuantity)));

        var lines = new List<MaterialLine>();
        foreach (var line in mfg.Lines)
        {
            var required = Math.Round(line.Quantity * (1m + line.LossRate) * quantity, 2);
            var available = usable.GetValueOrDefault(line.MaterialCode, 0m);
            var shortage = Math.Max(0m, Math.Round(required - available, 2));
            var mat = DemoCompanyProfile.Materials.FirstOrDefault(m => m.Code == line.MaterialCode);
            lines.Add(new MaterialLine(
                line.MaterialCode,
                mat.Name ?? line.MaterialCode,
                mat.Unit ?? string.Empty,
                required,
                available,
                shortage,
                shortage <= 0m));
        }

        var satisfied = lines.Count(x => x.Satisfied);
        var rate = lines.Count == 0 ? 0m : Math.Round((decimal)satisfied / lines.Count, 4);
        return new KittingResult(sku, quantity, "satisfied_lines/total_lines", lines.Count, satisfied, rate, satisfied == lines.Count, lines);
    }

    /// <summary>库存行的物料编码：优先 ProductCode，存量未回填则取 Spec 前缀（" · " 前第一段）。</summary>
    internal static string ResolveCode(WmsInventory inv)
    {
        if (!string.IsNullOrWhiteSpace(inv.ProductCode)) return inv.ProductCode.Trim();
        var spec = inv.Spec ?? string.Empty;
        var idx = spec.IndexOf(" · ", StringComparison.Ordinal);
        return (idx > 0 ? spec[..idx] : spec).Trim();
    }
}
