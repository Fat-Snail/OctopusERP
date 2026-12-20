using Microsoft.EntityFrameworkCore;
using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Services;

/// <summary>OMS 退款/退货完成后的自动入账：借销售收入（红冲）/ 贷银行存款，按售后单号幂等。</summary>
public class SalesRefundService(FinDbContext db, VoucherService voucherSvc, ArService arSvc)
{
    public async Task<(FinSalesRefund? Refund, string? Error)> PostRefundAsync(
        string afterSaleNo, string? orderNo, decimal amount, string refundType,
        long createdBy = 1, CancellationToken ct = default, long? crmContractId = null)
    {
        var refNo = (afterSaleNo ?? "").Trim();
        if (refNo.Length == 0) return (null, "售后单号不能为空");
        if (amount <= 0) return (null, "退款金额必须大于 0");
        if (refundType is not ("refund" or "return")) return (null, "仅 refund/return 需要退款凭证");

        var existing = await db.SalesRefunds.FirstOrDefaultAsync(x => x.AfterSaleNo == refNo, ct);
        if (existing is not null) return (existing, null);

        // 关联 CRM 合同的售后：先冲原应收（贷项通知单），再记银行退款结算；
        // 若没有应收或未收余额不足，则保留原来的直接借收入/贷银行分录，避免退款被阻塞。
        if (crmContractId is > 0)
        {
            var invoice = await arSvc.GetByContractIdAsync(crmContractId.Value);
            if (invoice is not null && invoice.Status != "void")
            {
                var existingNote = await db.ArCreditNotes.FirstOrDefaultAsync(x => x.AfterSaleNo == refNo, ct);
                if (existingNote is null)
                {
                    var outstanding = invoice.Amount - invoice.ReceivedAmount - invoice.CreditedAmount;
                    if (amount <= outstanding)
                    {
                        var (note, creditError) = await arSvc.CreateCreditNoteAsync(
                            invoice.InvoiceId, amount, $"OMS售后退款：{refNo}", createdBy, refNo);
                        if (creditError is not null || note is null) return (null, creditError ?? "贷项通知单生成失败");
                        existingNote = note;
                    }
                }
                if (existingNote is not null)
                {
                    var (settlement, settlementError) = await EnsureSettlementVoucherAsync(
                        refNo, orderNo, invoice.InvoiceId, amount, createdBy, ct);
                    if (settlement is null) return (null, settlementError);
                    var linkedRefund = new FinSalesRefund
                    {
                        AfterSaleNo = refNo, OrderNo = orderNo, RefundType = refundType,
                        Amount = amount, Status = "posted", VoucherId = settlement.VoucherId, CreatedAt = DateTime.UtcNow,
                    };
                    db.SalesRefunds.Add(linkedRefund);
                    await db.SaveChangesAsync(ct);
                    return (linkedRefund, null);
                }
            }
        }

        var existingVoucher = await db.Vouchers.FirstOrDefaultAsync(x => x.Source == "oms-refund" && x.SourceRef == refNo, ct);
        FinVoucher? voucher;
        if (existingVoucher is null)
        {
            var revenue = await db.Accounts.FirstAsync(x => x.AccountCode == "6001", ct);
            var bank = await db.Accounts.FirstAsync(x => x.AccountCode == "1002", ct);
            var (created, createError) = await voucherSvc.CreateAsync(new VoucherInput(
                null, DateTime.UtcNow, "normal",
                $"OMS售后退款：{refNo}" + (string.IsNullOrWhiteSpace(orderNo) ? "" : $" / 订单 {orderNo}"),
                "oms-refund", refNo,
                new List<VoucherEntryInput>
                {
                    new(revenue.AccountId, "冲减销售收入", amount, 0, "CNY"),
                    new(bank.AccountId, "退款银行支出", 0, amount, "CNY"),
                }), createdBy);
            if (created is null) return (null, createError);
            voucher = created;
        }
        else voucher = existingVoucher;

        if (voucher.Status != "posted")
        {
            var (posted, postError) = await voucherSvc.PostAsync(voucher.VoucherId);
            if (posted is null) return (null, postError);
            voucher = posted;
        }
        var refund = new FinSalesRefund
        {
            AfterSaleNo = refNo, OrderNo = orderNo, RefundType = refundType,
            Amount = amount, Status = "posted", VoucherId = voucher.VoucherId, CreatedAt = DateTime.UtcNow,
        };
        db.SalesRefunds.Add(refund);
        await db.SaveChangesAsync(ct);
        return (refund, null);
    }

    private async Task<(FinVoucher? Voucher, string? Error)> EnsureSettlementVoucherAsync(
        string afterSaleNo, string? orderNo, long invoiceId, decimal amount, long createdBy, CancellationToken ct)
    {
        var voucher = await db.Vouchers.FirstOrDefaultAsync(
            x => x.Source == "oms-refund-settlement" && x.SourceRef == afterSaleNo, ct);
        if (voucher is null)
        {
            var ar = await db.Accounts.FirstAsync(x => x.AccountCode == "1122", ct);
            var bank = await db.Accounts.FirstAsync(x => x.AccountCode == "1002", ct);
            var (created, createError) = await voucherSvc.CreateAsync(new VoucherInput(
                null, DateTime.UtcNow, "normal",
                $"OMS退款结算：{afterSaleNo}（冲销应收后银行退款）" + (string.IsNullOrWhiteSpace(orderNo) ? "" : $" / 订单 {orderNo}"),
                "oms-refund-settlement", afterSaleNo,
                new List<VoucherEntryInput>
                {
                    new(ar.AccountId, "贷项后应收余额结清", amount, 0, "CNY"),
                    new(bank.AccountId, "退款银行支出", 0, amount, "CNY"),
                }), createdBy);
            if (created is null) return (null, createError);
            voucher = created;
        }
        if (voucher.Status == "posted") return (voucher, null);
        var (posted, postError) = await voucherSvc.PostAsync(voucher.VoucherId);
        return (posted, postError);
    }

    public async Task<List<FinSalesRefund>> ListAsync(CancellationToken ct = default) =>
        await db.SalesRefunds.AsNoTracking().OrderByDescending(x => x.RefundId).Take(100).ToListAsync(ct);
}
