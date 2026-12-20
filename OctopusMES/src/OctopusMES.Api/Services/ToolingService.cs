using Microsoft.EntityFrameworkCore;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Services;

// ── YE-34：模具台账（归属 / 寿命模次 / 摊销方式）──────────────────────────

public sealed record ToolingInput(
    string Name, string? ToolingType, string? MaterialCode, long? SupplierId,
    string? Ownership, string? AmortizeMode, decimal Cost, decimal AmortizedQty,
    int? LifeShots, int? UsedShots, string? Status, string? Remark);

public sealed record ToolingRow(
    long ToolingId, string ToolingCode, string Name, string ToolingType, string? MaterialCode,
    long? SupplierId, string? SupplierName, string Ownership, string AmortizeMode,
    decimal Cost, decimal AmortizedQty, int? LifeShots, int UsedShots, int? LifeRemainingPct,
    string Status, string? Remark, DateTime CreatedAt, DateTime UpdatedAt);

public sealed record ToolingOverview(
    int Total, int Pending, int InProgress, int Trial, int MassProduction, int Retired,
    decimal TotalCost, decimal HiddenVariantCount);

/// <summary>模具/工装台账服务。模具是盲目盒询价里最大的价格变量：归属、寿命、摊销方式决定单价。</summary>
public class ToolingService(MesDbContext db)
{
    public static readonly string[] Ownerships = ["company", "supplier", "shared"];
    public static readonly string[] AmortizeModes = ["unit_price", "separate", "one_time"];
    public static readonly string[] Statuses = ["pending", "in_progress", "trial", "mass_production", "retired"];
    public static readonly string[] Types = ["injection", "hidden_variant", "blister"];

    public async Task<List<ToolingRow>> ListAsync(
        string? keyword = null, long? supplierId = null, string? status = null, CancellationToken ct = default)
    {
        var q = db.Toolings.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            q = q.Where(x => x.ToolingCode.Contains(kw) || x.Name.Contains(kw) ||
                             (x.MaterialCode != null && x.MaterialCode.Contains(kw)));
        }
        if (supplierId.HasValue) q = q.Where(x => x.SupplierId == supplierId.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);

        var list = await q.OrderByDescending(x => x.ToolingId).Take(200).ToListAsync(ct);
        var supplierIds = list.Where(x => x.SupplierId.HasValue).Select(x => x.SupplierId!.Value).Distinct().ToList();
        var suppliers = supplierIds.Count == 0
            ? new Dictionary<long, string>()
            : await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.SupplierId))
                .ToDictionaryAsync(s => s.SupplierId, s => s.SupplierName, ct);
        return list.Select(x => ToRow(x, suppliers.GetValueOrDefault(x.SupplierId ?? 0))).ToList();
    }

    public async Task<ToolingRow?> GetAsync(long id, CancellationToken ct = default)
    {
        var t = await db.Toolings.AsNoTracking().FirstOrDefaultAsync(x => x.ToolingId == id, ct);
        if (t is null) return null;
        var supplierName = t.SupplierId.HasValue
            ? await db.Suppliers.AsNoTracking().Where(s => s.SupplierId == t.SupplierId.Value)
                .Select(s => s.SupplierName).FirstOrDefaultAsync(ct) : null;
        return ToRow(t, supplierName);
    }

    public async Task<ToolingOverview> OverviewAsync(CancellationToken ct = default)
    {
        var rows = await db.Toolings.AsNoTracking().ToListAsync(ct);
        return new ToolingOverview(
            rows.Count,
            rows.Count(x => x.Status == "pending"),
            rows.Count(x => x.Status == "in_progress"),
            rows.Count(x => x.Status == "trial"),
            rows.Count(x => x.Status == "mass_production"),
            rows.Count(x => x.Status == "retired"),
            rows.Sum(x => x.Cost),
            rows.Count(x => x.ToolingType == "hidden_variant"));
    }

    public async Task<(ToolingRow? Tooling, string? Error)> CreateAsync(ToolingInput input, long userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) return (null, "模具名称不能为空");
        var type = Normalize(input.ToolingType, Types, "injection", out var typeErr);
        if (typeErr is not null) return (null, typeErr);
        var ownership = Normalize(input.Ownership, Ownerships, "company", out var ownErr);
        if (ownErr is not null) return (null, ownErr);
        var amortize = Normalize(input.AmortizeMode, AmortizeModes, "unit_price", out var amErr);
        if (amErr is not null) return (null, amErr);
        var status = Normalize(input.Status, Statuses, "pending", out var stErr);
        if (stErr is not null) return (null, stErr);
        if (input.Cost < 0) return (null, "模具费不能为负");
        if (input.AmortizedQty < 0) return (null, "摊销数量不能为负");
        if (input.LifeShots is < 0) return (null, "模具寿命不能为负");
        if (input.UsedShots is < 0) return (null, "已用模次不能为负");

        var entity = new MesTooling
        {
            ToolingCode = await NextCodeAsync(ct),
            Name = input.Name.Trim(),
            ToolingType = type!,
            MaterialCode = input.MaterialCode,
            SupplierId = input.SupplierId,
            Ownership = ownership!,
            AmortizeMode = amortize!,
            Cost = input.Cost,
            AmortizedQty = input.AmortizedQty,
            LifeShots = input.LifeShots,
            UsedShots = input.UsedShots ?? 0,
            Status = status!,
            Remark = input.Remark,
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        db.Toolings.Add(entity);
        await db.SaveChangesAsync(ct);
        return (await GetAsync(entity.ToolingId, ct), null);
    }

    public async Task<(ToolingRow? Tooling, string? Error)> UpdateAsync(long id, ToolingInput input, CancellationToken ct = default)
    {
        var entity = await db.Toolings.FirstOrDefaultAsync(x => x.ToolingId == id, ct);
        if (entity is null) return (null, "模具不存在");
        var type = Normalize(input.ToolingType, Types, entity.ToolingType, out var typeErr);
        if (typeErr is not null) return (null, typeErr);
        var ownership = Normalize(input.Ownership, Ownerships, entity.Ownership, out var ownErr);
        if (ownErr is not null) return (null, ownErr);
        var amortize = Normalize(input.AmortizeMode, AmortizeModes, entity.AmortizeMode, out var amErr);
        if (amErr is not null) return (null, amErr);
        var status = Normalize(input.Status, Statuses, entity.Status, out var stErr);
        if (stErr is not null) return (null, stErr);

        if (!string.IsNullOrWhiteSpace(input.Name)) entity.Name = input.Name.Trim();
        entity.ToolingType = type!;
        entity.MaterialCode = input.MaterialCode;
        entity.SupplierId = input.SupplierId;
        entity.Ownership = ownership!;
        entity.AmortizeMode = amortize!;
        entity.Cost = input.Cost;
        entity.AmortizedQty = input.AmortizedQty;
        entity.LifeShots = input.LifeShots;
        if (input.UsedShots.HasValue) entity.UsedShots = input.UsedShots.Value;
        entity.Status = status!;
        entity.Remark = input.Remark;
        entity.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return (await GetAsync(id, ct), null);
    }

    private static ToolingRow ToRow(MesTooling x, string? supplierName) =>
        new(x.ToolingId, x.ToolingCode, x.Name, x.ToolingType, x.MaterialCode,
            x.SupplierId, supplierName, x.Ownership, x.AmortizeMode,
            x.Cost, x.AmortizedQty, x.LifeShots, x.UsedShots,
            x.LifeShots is > 0 ? (int)Math.Round(Math.Max(0m, 1m - (decimal)x.UsedShots / x.LifeShots.Value) * 100m) : null,
            x.Status, x.Remark, x.CreatedAt, x.UpdatedAt);

    private static string? Normalize(string? raw, string[] allowed, string fallback, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        var v = raw.Trim().ToLowerInvariant();
        if (!allowed.Contains(v)) { error = $"非法取值：{raw}（可选 {string.Join("/", allowed)}）"; return null; }
        return v;
    }

    private async Task<string> NextCodeAsync(CancellationToken ct)
    {
        var prefix = $"TL-{DateTime.UtcNow:yyyyMMdd}-";
        var last = await db.Toolings.AsNoTracking().Where(x => x.ToolingCode.StartsWith(prefix))
            .OrderByDescending(x => x.ToolingCode).Select(x => x.ToolingCode).FirstOrDefaultAsync(ct);
        var seq = 1;
        if (last is not null && int.TryParse(last[prefix.Length..], out var n)) seq = n + 1;
        return $"{prefix}{seq:000}";
    }
}
