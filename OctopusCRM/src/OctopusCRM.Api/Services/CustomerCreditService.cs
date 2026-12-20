using Microsoft.EntityFrameworkCore;
using OctopusCRM.Api.Persistence;
using System.Text.Json;

namespace OctopusCRM.Api.Services;

public sealed record CustomerCreditView(
    long CustomerId, string CustomerName, decimal? CreditLimit, string CreditStatus,
    decimal UsedAmount, decimal? AvailableAmount, int OpenContractCount);

/// <summary>客户信用：已授信客户按下单未收余额占用额度；冻结客户禁止新增需赊销合同。</summary>
public class CustomerCreditService(CrmDbContext db, IHttpContextAccessor http)
{
    public async Task<CustomerCreditView?> GetAsync(long customerId, CancellationToken ct = default)
    {
        var customer = await db.Customers.AsNoTracking()
            .Where(x => x.CustomerId == customerId)
            .Select(x => new { x.CustomerId, x.CustomerName, x.CreditLimit, x.CreditStatus })
            .FirstOrDefaultAsync(ct);
        if (customer is null) return null;
        var (used, count) = await ExposureAsync(customerId, null, ct);
        return new CustomerCreditView(customer.CustomerId, customer.CustomerName, customer.CreditLimit,
            customer.CreditStatus ?? "active", used, customer.CreditLimit.HasValue ? customer.CreditLimit.Value - used : null, count);
    }

    public async Task<(bool Allowed, string? Error)> CheckAsync(
        long customerId, decimal amount, long? excludeContractId = null, CancellationToken ct = default)
    {
        var customer = await db.Customers.AsNoTracking()
            .Where(x => x.CustomerId == customerId)
            .Select(x => new { x.CreditLimit, x.CreditStatus })
            .FirstOrDefaultAsync(ct);
        if (customer is null) return (false, "客户不存在");
        if (string.Equals(customer.CreditStatus, "hold", StringComparison.OrdinalIgnoreCase))
            return (false, "客户信用已冻结，不能提交合同");
        if (!customer.CreditLimit.HasValue) return (true, null);

        var (used, _) = await ExposureAsync(customerId, excludeContractId, ct);
        if (used + amount > customer.CreditLimit.Value)
            return (false, $"信用额度不足：额度 {customer.CreditLimit.Value:F2}，已占用 {used:F2}，本次 {amount:F2}，可用 {customer.CreditLimit.Value - used:F2}");
        return (true, null);
    }

    public async Task<(CustomerCreditView? View, string? Error)> SetAsync(
        long customerId, decimal? creditLimit, string? creditStatus, string? reason, long userId)
    {
        if (creditLimit is < 0) return (null, "信用额度不能为负数");
        var status = string.IsNullOrWhiteSpace(creditStatus) ? "active" : creditStatus.Trim().ToLowerInvariant();
        if (status is not ("active" or "hold")) return (null, "信用状态必须是 active/hold");
        if (string.IsNullOrWhiteSpace(reason)) return (null, "授信变更必须填写原因");
        var customer = await db.Customers.FirstOrDefaultAsync(x => x.CustomerId == customerId);
        if (customer is null) return (null, "客户不存在");

        var oldLimit = customer.CreditLimit;
        var oldStatus = customer.CreditStatus ?? "active";
        customer.CreditLimit = creditLimit;
        customer.CreditStatus = status;
        customer.UpdatedAt = DateTime.UtcNow;
        db.CustomerAccessLogs.Add(new CrmCustomerAccessLog
        {
            CustomerId = customerId, UserId = userId,
            UserName = http.HttpContext?.User.FindFirst("name")?.Value,
            Action = "credit_change", Reason = reason.Trim(),
            Detail = JsonSerializer.Serialize(new
            {
                oldLimit, newLimit = creditLimit, oldStatus, newStatus = status,
            }),
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return (await GetAsync(customerId), null);
    }

    private async Task<(decimal Used, int Count)> ExposureAsync(long customerId, long? excludeContractId, CancellationToken ct)
    {
        var contracts = await db.Contracts.AsNoTracking()
            .Where(x => x.CustomerId == customerId && x.ContractId != excludeContractId
                        && x.Status != "draft" && x.Status != "cancelled" && x.Status != "terminated")
            .Select(x => new { x.ContractId, x.TotalAmount }).ToListAsync(ct);
        if (contracts.Count == 0) return (0m, 0);
        var ids = contracts.Select(x => x.ContractId).ToList();
        var paid = await db.Payments.AsNoTracking()
            .Where(x => ids.Contains(x.ContractId) && x.Status == "confirmed")
            .GroupBy(x => x.ContractId)
            .Select(g => new { ContractId = g.Key, Amount = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.ContractId, x => x.Amount, ct);
        return (contracts.Sum(x => Math.Max(0m, x.TotalAmount - paid.GetValueOrDefault(x.ContractId))), contracts.Count);
    }
}
