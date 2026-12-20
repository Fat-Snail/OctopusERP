using Microsoft.EntityFrameworkCore;
using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Services;

public sealed record FixedAssetInput(
    string AssetNo, string AssetName, string? Category, decimal OriginalCost,
    decimal? ResidualRate, int? UsefulLifeMonths, DateTime AcquisitionDate);

public sealed record FixedAssetDepreciationResult(
    long PeriodId, string PeriodCode, int AssetCount, decimal TotalAmount,
    long? VoucherId, string? VoucherNo);

/// <summary>固定资产卡片与直线法月折旧；同一资产+期间唯一、同期间只生成一张折旧凭证。</summary>
public class FixedAssetService(FinDbContext db, VoucherService voucherSvc)
{
    public async Task<List<FinFixedAsset>> ListAsync(CancellationToken ct = default) =>
        await db.FixedAssets.AsNoTracking().OrderBy(x => x.AssetNo).ToListAsync(ct);

    public Task<FinFixedAsset?> GetAsync(long id, CancellationToken ct = default) =>
        db.FixedAssets.AsNoTracking().FirstOrDefaultAsync(x => x.AssetId == id, ct);

    public async Task<(FinFixedAsset? Asset, string? Error)> CreateAsync(FixedAssetInput input, long userId, CancellationToken ct = default)
    {
        var no = (input.AssetNo ?? "").Trim();
        if (no.Length == 0) return (null, "资产编号不能为空");
        if (string.IsNullOrWhiteSpace(input.AssetName)) return (null, "资产名称不能为空");
        if (input.OriginalCost <= 0) return (null, "资产原值必须大于 0");
        if (input.ResidualRate is < 0 or >= 1) return (null, "净残值率必须在 [0,1) 之间");
        if (input.UsefulLifeMonths is <= 0 or > 600) return (null, "使用年限（月）必须在 1..600 之间");
        if (await db.FixedAssets.AnyAsync(x => x.AssetNo == no, ct)) return (null, $"资产编号 {no} 已存在");

        var asset = new FinFixedAsset
        {
            AssetNo = no, AssetName = input.AssetName.Trim(), Category = input.Category ?? "general",
            OriginalCost = input.OriginalCost, ResidualRate = input.ResidualRate ?? 0.05m,
            UsefulLifeMonths = input.UsefulLifeMonths ?? 60, AcquisitionDate = input.AcquisitionDate.Date,
            AccumulatedDepreciation = 0, NetBookValue = input.OriginalCost, Status = "active",
            CreatedBy = userId, CreatedAt = DateTime.UtcNow,
        };
        db.FixedAssets.Add(asset);
        await db.SaveChangesAsync(ct);
        return (asset, null);
    }

    public async Task<List<FinFixedAssetDepreciation>> ListDepreciationsAsync(long assetId, CancellationToken ct = default) =>
        await db.FixedAssetDepreciations.AsNoTracking().Where(x => x.AssetId == assetId)
            .OrderBy(x => x.PeriodId).ToListAsync(ct);

    /// <summary>出售或报废清理：转销原值/累计折旧，处置款与净值的差额计入资产处置损益。</summary>
    public async Task<(FinFixedAsset? Asset, FinVoucher? Voucher, string? Error)> DisposeAsync(
        long assetId, decimal proceeds, string? reason, long userId, CancellationToken ct = default)
    {
        var asset = await db.FixedAssets.FirstOrDefaultAsync(x => x.AssetId == assetId, ct);
        if (asset is null) return (null, null, "固定资产不存在");
        if (asset.Status == "disposed") return (null, null, "固定资产已处置");
        if (proceeds < 0) return (null, null, "处置款不能为负数");
        var netBook = asset.OriginalCost - asset.AccumulatedDepreciation;
        var gain = proceeds - netBook;
        var period = await voucherSvc.GetOrCreateCurrentPeriodAsync();
        if (period.Status == "closed") return (null, null, $"期间 {period.PeriodCode} 已关账");

        var entries = new List<VoucherEntryInput>();
        void Add(string code, string summary, decimal debit, decimal credit)
        {
            var account = db.Accounts.First(x => x.AccountCode == code);
            entries.Add(new VoucherEntryInput(account.AccountId, summary, debit, credit, "CNY"));
        }
        if (asset.AccumulatedDepreciation > 0) Add("1602", "转销累计折旧", asset.AccumulatedDepreciation, 0);
        if (proceeds > 0) Add("1002", "固定资产处置款", proceeds, 0);
        if (gain < 0) Add("6115", "资产处置损失", -gain, 0);
        Add("1601", "转销固定资产原值", 0, asset.OriginalCost);
        if (gain > 0) Add("6115", "资产处置收益", 0, gain);

        var (voucher, createError) = await voucherSvc.CreateAsync(new VoucherInput(
            period.PeriodId, DateTime.UtcNow, "normal",
            $"固定资产处置：{asset.AssetNo} {asset.AssetName}" + (string.IsNullOrWhiteSpace(reason) ? "" : $"（{reason}）"),
            "fixed-asset-disposal", asset.AssetId.ToString(), entries), userId);
        if (voucher is null) return (null, null, createError);
        var (posted, postError) = await voucherSvc.PostAsync(voucher.VoucherId);
        if (posted is null) return (null, null, postError);
        asset.Status = "disposed";
        asset.DisposedAt = DateTime.UtcNow;
        asset.DisposalProceeds = proceeds;
        asset.DisposalVoucherId = posted.VoucherId;
        await db.SaveChangesAsync(ct);
        return (asset, posted, null);
    }

    public async Task<(FixedAssetDepreciationResult? Result, string? Error)> RunDepreciationAsync(
        long periodId, long userId, CancellationToken ct = default)
    {
        var period = await db.Periods.FirstOrDefaultAsync(x => x.PeriodId == periodId, ct);
        if (period is null) return (null, "期间不存在");

        var existingEntries = await db.FixedAssetDepreciations.Where(x => x.PeriodId == periodId).ToListAsync(ct);
        var existingVoucher = await db.Vouchers.FirstOrDefaultAsync(
            x => x.Source == "fixed-asset-depreciation" && x.SourceRef == period.PeriodCode, ct);
        if (existingEntries.Count > 0 || existingVoucher is not null)
            return (new FixedAssetDepreciationResult(periodId, period.PeriodCode, existingEntries.Count,
                existingEntries.Sum(x => x.Amount), existingVoucher?.VoucherId, existingVoucher?.VoucherNo), null);
        if (period.Status == "closed") return (null, $"期间 {period.PeriodCode} 已关账，不能计提折旧");

        var assets = await db.FixedAssets.Where(x => x.Status == "active").OrderBy(x => x.AssetId).ToListAsync(ct);
        var entries = new List<FinFixedAssetDepreciation>();
        foreach (var asset in assets)
        {
            var elapsed = (period.Year - asset.AcquisitionDate.Year) * 12 + period.Month - asset.AcquisitionDate.Month;
            if (elapsed <= 0) continue;
            var depreciable = Math.Round(asset.OriginalCost * (1m - asset.ResidualRate), 2, MidpointRounding.AwayFromZero);
            var target = elapsed >= asset.UsefulLifeMonths
                ? depreciable
                : Math.Round(depreciable * elapsed / asset.UsefulLifeMonths, 2, MidpointRounding.AwayFromZero);
            var amount = Math.Round(target - asset.AccumulatedDepreciation, 2, MidpointRounding.AwayFromZero);
            if (amount <= 0) continue;
            asset.AccumulatedDepreciation += amount;
            asset.NetBookValue = asset.OriginalCost - asset.AccumulatedDepreciation;
            entries.Add(new FinFixedAssetDepreciation
            {
                AssetId = asset.AssetId, PeriodId = periodId, Amount = amount, CreatedAt = DateTime.UtcNow,
            });
        }
        if (entries.Count == 0)
            return (new FixedAssetDepreciationResult(periodId, period.PeriodCode, 0, 0, null, null), null);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.FixedAssetDepreciations.AddRange(entries);
        var total = entries.Sum(x => x.Amount);
        var expense = await db.Accounts.FirstAsync(x => x.AccountCode == "6602", ct);
        var accumulated = await db.Accounts.FirstAsync(x => x.AccountCode == "1602", ct);
        var (voucher, createError) = await voucherSvc.CreateAsync(new VoucherInput(
            periodId, new DateTime(period.Year, period.Month, 28, 0, 0, 0, DateTimeKind.Utc),
            "normal", $"计提固定资产折旧 {period.PeriodCode}",
            "fixed-asset-depreciation", period.PeriodCode,
            new List<VoucherEntryInput>
            {
                new(expense.AccountId, "固定资产折旧", total, 0, "CNY"),
                new(accumulated.AccountId, "累计折旧", 0, total, "CNY"),
            }), userId);
        if (voucher is null)
        {
            await tx.RollbackAsync(ct);
            return (null, createError);
        }
        var (posted, postError) = await voucherSvc.PostAsync(voucher.VoucherId);
        if (posted is null)
        {
            await tx.RollbackAsync(ct);
            return (null, postError);
        }
        foreach (var entry in entries) entry.VoucherId = posted.VoucherId;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (new FixedAssetDepreciationResult(periodId, period.PeriodCode, entries.Count, total,
            posted.VoucherId, posted.VoucherNo), null);
    }
}
