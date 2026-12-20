using Microsoft.EntityFrameworkCore;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Services;

// ── YE-34：IQC 来料检验（刮花/色差/烫金偏移 → 补货/返工/退货/让步）──────────

public sealed record IqcInput(
    long PurchaseId, long? SupplierId, long? InboundId, decimal InspectedQty, decimal QualifiedQty,
    decimal DefectQty, string? DefectType, string? Disposition, DateTime? ReplacementDueDate,
    string? PhotoUrl, string? Remark, DateTime? InspectedAt);

public sealed record IqcRow(
    long InspectionId, string InspectionCode, long PurchaseId, string? PurchaseCode,
    long? SupplierId, string? SupplierName, long? InboundId,
    DateTime InspectedAt, decimal InspectedQty, decimal QualifiedQty, decimal DefectQty,
    string DefectType, string Disposition, DateTime? ReplacementDueDate, string? PhotoUrl,
    string? Remark, long InspectedBy, bool HasException);

/// <summary>来料检验服务。异常口径：处置不为 accept 即计异常（需补货/返工/退货/让步跟踪）。</summary>
public class IqcService(MesDbContext db)
{
    public static readonly string[] DefectTypes = ["scratch", "color", "hot_stamp_offset", "damage", "other"];
    public static readonly string[] Dispositions = ["accept", "rework", "return", "replace", "concession"];

    public async Task<List<IqcRow>> ListAsync(
        long? supplierId = null, long? purchaseId = null, string? disposition = null,
        string? keyword = null, CancellationToken ct = default)
    {
        var q = db.IqcInspections.AsNoTracking().AsQueryable();
        if (supplierId.HasValue) q = q.Where(x => x.SupplierId == supplierId.Value);
        if (purchaseId.HasValue) q = q.Where(x => x.PurchaseId == purchaseId.Value);
        if (!string.IsNullOrWhiteSpace(disposition)) q = q.Where(x => x.Disposition == disposition);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            q = q.Where(x => x.InspectionCode.Contains(kw) || (x.Remark != null && x.Remark.Contains(kw)));
        }
        var list = await q.OrderByDescending(x => x.InspectionId).Take(200).ToListAsync(ct);

        var purchaseIds = list.Select(x => x.PurchaseId).Distinct().ToList();
        var purchases = purchaseIds.Count == 0
            ? new Dictionary<long, MesPurchaseOrder>()
            : (await db.PurchaseOrders.AsNoTracking().Where(p => purchaseIds.Contains(p.PurchaseId)).ToListAsync(ct))
                .ToDictionary(p => p.PurchaseId);
        var supplierIds = list.Where(x => x.SupplierId.HasValue).Select(x => x.SupplierId!.Value).Distinct().ToList();
        var suppliers = supplierIds.Count == 0
            ? new Dictionary<long, string>()
            : await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.SupplierId))
                .ToDictionaryAsync(s => s.SupplierId, s => s.SupplierName, ct);

        return list.Select(x =>
        {
            purchases.TryGetValue(x.PurchaseId, out var po);
            return new IqcRow(
                x.InspectionId, x.InspectionCode, x.PurchaseId, po?.PurchaseCode,
                x.SupplierId,
                x.SupplierId.HasValue ? suppliers.GetValueOrDefault(x.SupplierId.Value) : null,
                x.InboundId, x.InspectedAt, x.InspectedQty, x.QualifiedQty, x.DefectQty,
                x.DefectType, x.Disposition, x.ReplacementDueDate, x.PhotoUrl, x.Remark,
                x.InspectedBy, x.Disposition != "accept");
        }).ToList();
    }

    public async Task<List<IqcRow>> PendingExceptionsAsync(int take = 50, CancellationToken ct = default)
    {
        var all = await ListAsync(ct: ct);
        return all.Where(x => x.HasException).OrderByDescending(x => x.InspectionId).Take(take).ToList();
    }

    public async Task<(IqcRow? Inspection, string? Error)> CreateAsync(IqcInput input, long userId, CancellationToken ct = default)
    {
        var purchase = await db.PurchaseOrders.AsNoTracking().FirstOrDefaultAsync(x => x.PurchaseId == input.PurchaseId, ct);
        if (purchase is null) return (null, "采购单不存在");
        if (input.InspectedQty < 0 || input.QualifiedQty < 0 || input.DefectQty < 0) return (null, "检验数量不能为负");
        if (input.QualifiedQty + input.DefectQty > input.InspectedQty + 0.0001m)
            return (null, "合格数 + 不良数不能超过抽检数");
        var defectType = (input.DefectType ?? "other").Trim().ToLowerInvariant();
        if (!DefectTypes.Contains(defectType)) return (null, $"非法不良类型：{input.DefectType}");
        var disposition = (input.Disposition ?? "accept").Trim().ToLowerInvariant();
        if (!Dispositions.Contains(disposition)) return (null, $"非法处置方式：{input.Disposition}");

        var entity = new MesIqcInspection
        {
            InspectionCode = await NextCodeAsync(ct),
            PurchaseId = input.PurchaseId,
            SupplierId = input.SupplierId ?? purchase.SupplierId,
            InboundId = input.InboundId,
            InspectedAt = (input.InspectedAt ?? DateTime.UtcNow).ToUniversalTime(),
            InspectedQty = input.InspectedQty,
            QualifiedQty = input.QualifiedQty,
            DefectQty = input.DefectQty,
            DefectType = defectType,
            Disposition = disposition,
            ReplacementDueDate = input.ReplacementDueDate?.ToUniversalTime(),
            PhotoUrl = input.PhotoUrl,
            Remark = input.Remark,
            InspectedBy = userId,
            CreatedAt = DateTime.UtcNow,
        };
        db.IqcInspections.Add(entity);
        await db.SaveChangesAsync(ct);
        var rows = await ListAsync(purchaseId: entity.PurchaseId, ct: ct);
        return (rows.FirstOrDefault(x => x.InspectionId == entity.InspectionId), null);
    }

    public async Task<(IqcRow? Inspection, string? Error)> UpdateAsync(long id, IqcInput input, CancellationToken ct = default)
    {
        var entity = await db.IqcInspections.FirstOrDefaultAsync(x => x.InspectionId == id, ct);
        if (entity is null) return (null, "检验记录不存在");
        if (input.InspectedQty < 0 || input.QualifiedQty < 0 || input.DefectQty < 0) return (null, "检验数量不能为负");
        var defectType = (input.DefectType ?? entity.DefectType).Trim().ToLowerInvariant();
        if (!DefectTypes.Contains(defectType)) return (null, $"非法不良类型：{input.DefectType}");
        var disposition = (input.Disposition ?? entity.Disposition).Trim().ToLowerInvariant();
        if (!Dispositions.Contains(disposition)) return (null, $"非法处置方式：{input.Disposition}");

        entity.InspectedQty = input.InspectedQty;
        entity.QualifiedQty = input.QualifiedQty;
        entity.DefectQty = input.DefectQty;
        entity.DefectType = defectType;
        entity.Disposition = disposition;
        entity.ReplacementDueDate = input.ReplacementDueDate?.ToUniversalTime();
        entity.PhotoUrl = input.PhotoUrl;
        entity.Remark = input.Remark;
        if (input.InspectedAt.HasValue) entity.InspectedAt = input.InspectedAt.Value.ToUniversalTime();
        await db.SaveChangesAsync(ct);
        var rows = await ListAsync(purchaseId: entity.PurchaseId, ct: ct);
        return (rows.FirstOrDefault(x => x.InspectionId == entity.InspectionId), null);
    }

    private async Task<string> NextCodeAsync(CancellationToken ct)
    {
        var prefix = $"IQC-{DateTime.UtcNow:yyyyMMdd}-";
        var last = await db.IqcInspections.AsNoTracking().Where(x => x.InspectionCode.StartsWith(prefix))
            .OrderByDescending(x => x.InspectionCode).Select(x => x.InspectionCode).FirstOrDefaultAsync(ct);
        var seq = 1;
        if (last is not null && int.TryParse(last[prefix.Length..], out var n)) seq = n + 1;
        return $"{prefix}{seq:000}";
    }
}
