using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Services;

/// <summary>FIN 凭证列表自定义筛选允许字段（白名单，与前端 finFilterFields.ts 对齐）。</summary>
public static class FinFilterSpecs
{
    public static IReadOnlyList<FilterFieldSpec> Vouchers =>
    [
        new("voucherNo", FilterValueKind.String, nameof(FinVoucher.VoucherNo)),
        new("voucherType", FilterValueKind.String, nameof(FinVoucher.VoucherType)),
        new("summary", FilterValueKind.String, nameof(FinVoucher.Summary)),
        new("status", FilterValueKind.String, nameof(FinVoucher.Status)),
        new("source", FilterValueKind.String, nameof(FinVoucher.Source)),
        new("sourceRef", FilterValueKind.String, nameof(FinVoucher.SourceRef)),
        new("periodId", FilterValueKind.Long, nameof(FinVoucher.PeriodId)),
        new("totalDebit", FilterValueKind.Decimal, nameof(FinVoucher.TotalDebit)),
        new("totalCredit", FilterValueKind.Decimal, nameof(FinVoucher.TotalCredit)),
        new("voucherDate", FilterValueKind.Date, nameof(FinVoucher.VoucherDate)),
        new("postedAt", FilterValueKind.Date, nameof(FinVoucher.PostedAt)),
        new("createdAt", FilterValueKind.Date, nameof(FinVoucher.CreatedAt)),
    ];
}
