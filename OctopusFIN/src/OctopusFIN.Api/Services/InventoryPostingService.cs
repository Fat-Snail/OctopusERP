using Microsoft.EntityFrameworkCore;
using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Services;

/// <summary>销售出库成本结转：按 WMS 传回的移动平均成本，生成并过账 借COGS / 贷库存商品 凭证。</summary>
public class InventoryPostingService(FinDbContext db, VoucherService voucherSvc)
{
    public async Task<(FinVoucher? Voucher, string? Error)> PostCogsAsync(
        string outboundCode, decimal amount, long createdBy = 1, CancellationToken ct = default)
    {
        var refNo = (outboundCode ?? "").Trim();
        if (refNo.Length == 0) return (null, "出库单号不能为空");
        if (amount <= 0) return (null, "成本金额必须大于 0");

        var existing = await db.Vouchers.FirstOrDefaultAsync(x => x.Source == "wms-cogs" && x.SourceRef == refNo, ct);
        if (existing is not null)
        {
            if (existing.Status == "posted") return (existing, null);
            var (postedExisting, existingPostError) = await voucherSvc.PostAsync(existing.VoucherId);
            return (postedExisting, existingPostError);
        }

        var cogs = await db.Accounts.FirstAsync(x => x.AccountCode == "6401", ct);
        var stock = await db.Accounts.FirstAsync(x => x.AccountCode == "1405", ct);
        var (voucher, createError) = await voucherSvc.CreateAsync(new VoucherInput(
            null, DateTime.UtcNow, "normal",
            $"销售出库成本结转：{refNo}",
            "wms-cogs", refNo,
            new List<VoucherEntryInput>
            {
                new(cogs.AccountId, "结转销售成本", amount, 0, "CNY"),
                new(stock.AccountId, "库存商品转出", 0, amount, "CNY"),
            }), createdBy);
        if (voucher is null) return (null, createError);
        var (posted, postError) = await voucherSvc.PostAsync(voucher.VoucherId);
        return (posted ?? voucher, postError);
    }

    /// <summary>退货入库成本回冲：借库存商品 / 贷主营业务成本，按 RMA 单号幂等。</summary>
    public async Task<(FinVoucher? Voucher, string? Error)> ReverseCogsAsync(
        string rmaNo, decimal amount, long createdBy = 1, CancellationToken ct = default)
    {
        var refNo = (rmaNo ?? "").Trim();
        if (refNo.Length == 0) return (null, "RMA 单号不能为空");
        if (amount <= 0) return (null, "回冲成本金额必须大于 0");
        var existing = await db.Vouchers.FirstOrDefaultAsync(
            x => x.Source == "wms-return-cogs" && x.SourceRef == refNo, ct);
        if (existing is not null)
        {
            if (existing.Status == "posted") return (existing, null);
            var (postedExisting, existingError) = await voucherSvc.PostAsync(existing.VoucherId);
            return (postedExisting, existingError);
        }

        var stock = await db.Accounts.FirstAsync(x => x.AccountCode == "1405", ct);
        var cogs = await db.Accounts.FirstAsync(x => x.AccountCode == "6401", ct);
        var (voucher, createError) = await voucherSvc.CreateAsync(new VoucherInput(
            null, DateTime.UtcNow, "normal", $"退货入库成本回冲：{refNo}",
            "wms-return-cogs", refNo,
            new List<VoucherEntryInput>
            {
                new(stock.AccountId, "退货入库存商品", amount, 0, "CNY"),
                new(cogs.AccountId, "冲回主营业务成本", 0, amount, "CNY"),
            }), createdBy);
        if (voucher is null) return (null, createError);
        var (posted, postError) = await voucherSvc.PostAsync(voucher.VoucherId);
        return (posted ?? voucher, postError);
    }
}
