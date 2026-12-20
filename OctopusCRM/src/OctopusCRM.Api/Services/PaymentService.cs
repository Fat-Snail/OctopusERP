using Microsoft.EntityFrameworkCore;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Services;

/// <summary>回款提交、审批回调与确认。大额回款必须经 OA 通过后才能核销 FIN 应收。</summary>
public class PaymentService(CrmDbContext db, OaApprovalClient oa, WebhookSender webhook, CrmOutboxService outbox)
{
    public const decimal ApprovalThreshold = 100000m;

    public async Task<(long OaApprovalId, string? Error)> SubmitAsync(long paymentId)
    {
        var payment = await db.Payments.FindAsync(paymentId);
        if (payment is null) return (0, "回款记录不存在");
        if (payment.Status != "pending") return (0, "仅待确认状态可提交审批");

        var contract = await db.Contracts.FindAsync(payment.ContractId);
        var (oaId, error) = await oa.SubmitAsync("Webhooks:PaymentApprovalTemplateId",
            $"回款审批 {payment.PaymentId}", new
            {
                paymentId = payment.PaymentId,
                contractId = payment.ContractId,
                amount = payment.Amount,
                paymentMethod = payment.PaymentMethod,
                bankReference = payment.BankReference,
                contractCode = contract?.ContractCode,
                customerId = contract?.CustomerId,
            });
        if (oaId is null) return (0, error ?? "OA 审批提交失败");

        payment.Status = "pending_approval";
        payment.OaApprovalId = oaId.Value;
        await db.SaveChangesAsync();
        return (oaId.Value, null);
    }

    public async Task<string?> ApprovalCallbackAsync(long oaApprovalId, bool approved)
    {
        var payment = await db.Payments.FirstOrDefaultAsync(x => x.OaApprovalId == oaApprovalId);
        if (payment is null || payment.Status != "pending_approval") return null;
        if (!approved)
        {
            payment.Status = "pending";
            payment.OaApprovalId = null;
            await db.SaveChangesAsync();
            return null;
        }

        // 先暂存为“已审批待核销”，只有 FIN 确认收到才推进到 confirmed。
        payment.Status = "approved";
        await db.SaveChangesAsync();
        if (!await NotifyFinAsync(payment))
        {
            await QueueFinPaymentAsync(payment);
            return $"回款 {payment.PaymentId} 已审批，但 FIN 核销失败，已进入自动重试队列";
        }
        payment.Status = "confirmed";
        await db.SaveChangesAsync();
        return null;
    }

    public async Task<string?> ConfirmAsync(long paymentId)
    {
        var payment = await db.Payments.FindAsync(paymentId);
        if (payment is null) return "回款记录不存在";
        if (payment.Status == "pending_approval") return "回款正在审批中，不能绕过审批确认";
        if (payment.Status is not ("pending" or "approved")) return "无法确认当前状态的回款";
        if (payment.Status == "pending" && payment.Amount >= ApprovalThreshold)
            return "大额回款必须先提交 OA 审批";

        // 先让 FIN 幂等核销，成功后再落本地 confirmed；网络失败保留原状态可安全重试。
        if (!await NotifyFinAsync(payment))
        {
            await QueueFinPaymentAsync(payment);
            return $"FIN 核销失败，回款 {payment.PaymentId} 尚未确认，已进入自动重试队列";
        }
        payment.Status = "confirmed";
        await db.SaveChangesAsync();
        return null;
    }

    private async Task<bool> NotifyFinAsync(CrmPayment payment)
    {
        // 下发失败不会回滚已审批的回款；FIN 端以 crmPaymentId 幂等接收，后续由补偿重试补发。
        return await webhook.PostToFinAsync("/api/webhook/crm/payment-received", BuildFinPayload(payment));
    }

    private static object BuildFinPayload(CrmPayment payment) => new
    {
        crmContractId = payment.ContractId,
        crmPaymentId = payment.PaymentId,
        amount = payment.Amount,
        paymentMethod = payment.PaymentMethod,
        bankReference = payment.BankReference,
    };

    /// <summary>FIN 不可用时只入队一条待发事件；重复确认不会累加多条相同回款。</summary>
    private async Task QueueFinPaymentAsync(CrmPayment payment)
    {
        var marker = $"\"crmPaymentId\":{payment.PaymentId}";
        var pending = await db.OutboxMessages.AnyAsync(x => x.Status == "pending" && x.Target == "FIN"
            && x.Path == "/api/webhook/crm/payment-received" && x.PayloadJson.Contains(marker));
        if (!pending)
        {
            outbox.Add("FIN", "/api/webhook/crm/payment-received", BuildFinPayload(payment));
            await db.SaveChangesAsync();
        }
    }
}
