using Microsoft.EntityFrameworkCore;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Services;

// ── YE-34：供应商绩效台账（交期达成率 / 质量合格率 / 异常次数 / 采购金额）──

public sealed record SupplierScorecardRow(
    long SupplierId, string SupplierCode, string SupplierName, string? Category, int Level,
    int PoCount, decimal TotalAmount,
    int DeliveredCount, int OnTimeCount, decimal? OnTimeRate,
    int InspectionCount, decimal InspectedQty, decimal QualifiedQty, decimal DefectQty,
    decimal? DefectRate, decimal? QualityRate, int ExceptionCount);

public sealed record SupplierScorecardResult(DateTime GeneratedAt, IReadOnlyList<SupplierScorecardRow> Rows);

/// <summary>
/// 供应商绩效：全部从采购单 / 里程碑 / IQC 现算，不落冗余表。
/// 交期达成口径：采购单的里程碑全部完成视为已交付；最后一道里程碑实际完成日 ≤ 计划日视为按期。
/// </summary>
public class SupplierScorecardService(MesDbContext db)
{
    public async Task<SupplierScorecardResult> GetAsync(string? category = null, CancellationToken ct = default)
    {
        var suppliers = await db.Suppliers.AsNoTracking().ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(category))
            suppliers = suppliers.Where(s => string.Equals(s.Category, category.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

        var supplierIds = suppliers.Select(s => s.SupplierId).ToList();
        var purchases = await db.PurchaseOrders.AsNoTracking()
            .Where(p => supplierIds.Contains(p.SupplierId)).ToListAsync(ct);
        var purchaseIds = purchases.Select(p => p.PurchaseId).ToList();
        var milestones = await db.PurchaseMilestones.AsNoTracking()
            .Where(m => purchaseIds.Contains(m.PurchaseId)).ToListAsync(ct);
        var inspections = await db.IqcInspections.AsNoTracking()
            .Where(i => i.SupplierId != null && supplierIds.Contains(i.SupplierId.Value)).ToListAsync(ct);

        var milestonesByPurchase = milestones.GroupBy(m => m.PurchaseId)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Sequence).ToList());
        var inspBySupplier = inspections.GroupBy(i => i.SupplierId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var rows = new List<SupplierScorecardRow>();
        foreach (var s in suppliers.OrderBy(s => s.SupplierId))
        {
            var pos = purchases.Where(p => p.SupplierId == s.SupplierId).ToList();
            if (pos.Count == 0 && !inspBySupplier.ContainsKey(s.SupplierId)) continue;

            var delivered = 0;
            var onTime = 0;
            foreach (var po in pos)
            {
                if (!milestonesByPurchase.TryGetValue(po.PurchaseId, out var ms) || ms.Count == 0) continue;
                var allDone = ms.All(m => m.Status == "done" || m.ActualDate.HasValue);
                if (!allDone) continue;
                delivered++;
                var last = ms.OrderByDescending(m => m.Sequence).First();
                var actual = last.ActualDate ?? last.UpdatedAt;
                if (last.PlannedDate is null || actual.Date <= last.PlannedDate.Value.Date) onTime++;
            }

            var insp = inspBySupplier.GetValueOrDefault(s.SupplierId) ?? [];
            var inspectedQty = insp.Sum(i => i.InspectedQty);
            var qualifiedQty = insp.Sum(i => i.QualifiedQty);
            var defectQty = insp.Sum(i => i.DefectQty);
            var exceptions = insp.Count(i => i.Disposition != "accept");

            rows.Add(new SupplierScorecardRow(
                s.SupplierId, s.SupplierCode, s.SupplierName, s.Category, s.Level,
                pos.Count,
                Math.Round(pos.Sum(p => p.TotalAmount), 2, MidpointRounding.AwayFromZero),
                delivered, onTime,
                delivered > 0 ? Math.Round((decimal)onTime / delivered, 4, MidpointRounding.AwayFromZero) : null,
                insp.Count, inspectedQty, qualifiedQty, defectQty,
                inspectedQty > 0 ? Math.Round(defectQty / inspectedQty, 4, MidpointRounding.AwayFromZero) : null,
                inspectedQty > 0 ? Math.Round(qualifiedQty / inspectedQty, 4, MidpointRounding.AwayFromZero) : null,
                exceptions));
        }

        return new SupplierScorecardResult(DateTime.UtcNow,
            rows.OrderByDescending(r => r.TotalAmount).ThenBy(r => r.SupplierId).ToList());
    }
}
