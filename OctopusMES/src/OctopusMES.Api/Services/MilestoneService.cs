using Microsoft.EntityFrameworkCore;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Services;

// ── YE-34：采购单交期里程碑（开模→泥样→注塑→上色→组装→包装）──────────────

public sealed record MilestoneInput(
    string Name, int? Sequence, DateTime? PlannedDate, DateTime? ActualDate, string? Status, string? Note);

public sealed record MilestoneRow(
    long MilestoneId, long PurchaseId, string? PurchaseCode, string? SupplierName,
    int Sequence, string Name, DateTime? PlannedDate, DateTime? ActualDate,
    string Status, bool IsOverdue, string? Note, DateTime UpdatedAt);

/// <summary>
/// 交期里程碑服务：采购单不再只有一个 ExpectedDelivery，而是分段跟催。
/// 逾期判定：未实际完成且 PlannedDate 早于今天 → 计算为 delayed（不改库，读时计算）。
/// </summary>
public class MilestoneService(MesDbContext db)
{
    public static readonly string[] Statuses = ["pending", "in_progress", "done", "delayed"];

    /// <summary>计算有效状态：有实际日期视为 done；未完成且计划日已过 → delayed。</summary>
    public static (string Status, bool IsOverdue) ResolveStatus(MesPurchaseMilestone m, DateTime todayUtc)
    {
        if (m.ActualDate.HasValue || m.Status == "done") return ("done", false);
        if (m.PlannedDate.HasValue && m.PlannedDate.Value.Date < todayUtc.Date) return ("delayed", true);
        return (m.Status == "delayed" ? "in_progress" : m.Status, false);
    }

    public async Task<List<MilestoneRow>> ListByPurchaseAsync(long purchaseId, CancellationToken ct = default)
    {
        var rows = await db.PurchaseMilestones.AsNoTracking()
            .Where(x => x.PurchaseId == purchaseId).OrderBy(x => x.Sequence).ToListAsync(ct);
        var purchase = await db.PurchaseOrders.AsNoTracking().Include(x => x.Supplier)
            .FirstOrDefaultAsync(x => x.PurchaseId == purchaseId, ct);
        var today = DateTime.UtcNow;
        return rows.Select(m => ToRow(m, purchase?.PurchaseCode, purchase?.Supplier?.SupplierName, today)).ToList();
    }

    public async Task<List<MilestoneRow>> ListOverdueAsync(int take = 50, CancellationToken ct = default)
    {
        var today = DateTime.UtcNow;
        var rows = await db.PurchaseMilestones.AsNoTracking()
            .Where(x => x.ActualDate == null && x.Status != "done" && x.PlannedDate != null && x.PlannedDate < today)
            .OrderBy(x => x.PlannedDate).Take(take).ToListAsync(ct);
        var purchaseIds = rows.Select(x => x.PurchaseId).Distinct().ToList();
        var purchases = await db.PurchaseOrders.AsNoTracking().Include(x => x.Supplier)
            .Where(x => purchaseIds.Contains(x.PurchaseId)).ToListAsync(ct);
        var map = purchases.ToDictionary(x => x.PurchaseId);
        return rows.Select(m =>
        {
            map.TryGetValue(m.PurchaseId, out var p);
            return ToRow(m, p?.PurchaseCode, p?.Supplier?.SupplierName, today);
        }).ToList();
    }

    public async Task<(List<MilestoneRow>? Rows, string? Error)> CreateAsync(
        long purchaseId, MilestoneInput input, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) return (null, "里程碑名称不能为空");
        if (!await db.PurchaseOrders.AnyAsync(x => x.PurchaseId == purchaseId, ct)) return (null, "采购单不存在");
        var status = (input.Status ?? "pending").Trim().ToLowerInvariant();
        if (!Statuses.Contains(status)) return (null, $"非法状态：{input.Status}");

        var seq = input.Sequence > 0
            ? input.Sequence.Value
            : (await db.PurchaseMilestones.Where(x => x.PurchaseId == purchaseId)
                .MaxAsync(x => (int?)x.Sequence, ct) ?? 0) + 1;
        if (await db.PurchaseMilestones.AnyAsync(x => x.PurchaseId == purchaseId && x.Sequence == seq, ct))
            return (null, $"序号 {seq} 已存在");

        db.PurchaseMilestones.Add(new MesPurchaseMilestone
        {
            PurchaseId = purchaseId,
            Sequence = seq,
            Name = input.Name.Trim(),
            PlannedDate = input.PlannedDate?.ToUniversalTime(),
            ActualDate = input.ActualDate?.ToUniversalTime(),
            Status = input.ActualDate.HasValue ? "done" : status,
            Note = input.Note,
            UpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        return (await ListByPurchaseAsync(purchaseId, ct), null);
    }

    public async Task<(List<MilestoneRow>? Rows, string? Error)> UpdateAsync(
        long milestoneId, MilestoneInput input, CancellationToken ct = default)
    {
        var m = await db.PurchaseMilestones.FirstOrDefaultAsync(x => x.MilestoneId == milestoneId, ct);
        if (m is null) return (null, "里程碑不存在");
        if (!string.IsNullOrWhiteSpace(input.Name)) m.Name = input.Name.Trim();
        if (input.PlannedDate.HasValue) m.PlannedDate = input.PlannedDate.Value.ToUniversalTime();
        if (input.ActualDate.HasValue)
        {
            m.ActualDate = input.ActualDate.Value.ToUniversalTime();
            m.Status = "done";
        }
        else if (!string.IsNullOrWhiteSpace(input.Status))
        {
            var status = input.Status.Trim().ToLowerInvariant();
            if (!Statuses.Contains(status)) return (null, $"非法状态：{input.Status}");
            m.Status = status;
            if (status != "done") m.ActualDate = null;
        }
        if (input.Note is not null) m.Note = input.Note;
        m.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return (await ListByPurchaseAsync(m.PurchaseId, ct), null);
    }

    private static MilestoneRow ToRow(MesPurchaseMilestone m, string? purchaseCode, string? supplierName, DateTime today)
    {
        var (status, overdue) = ResolveStatus(m, today);
        return new MilestoneRow(m.MilestoneId, m.PurchaseId, purchaseCode, supplierName,
            m.Sequence, m.Name, m.PlannedDate, m.ActualDate, status, overdue, m.Note, m.UpdatedAt);
    }
}
