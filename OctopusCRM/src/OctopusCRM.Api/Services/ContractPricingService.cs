using Microsoft.EntityFrameworkCore;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Services;

/// <summary>
/// P3 定价锁定：报价转合同默认锁定单价；改价需显式解锁并留痕。
/// </summary>
public class ContractPricingService(CrmDbContext db, IHttpContextAccessor http)
{
    private long CurrentUserId =>
        long.TryParse(http.HttpContext?.User?.FindFirst("sub")?.Value, out var id) ? id : 0;
    private string CurrentUserName =>
        http.HttpContext?.User?.FindFirst("name")?.Value ?? "system";

    /// <summary>转合同后锁定所有明细价格。</summary>
    public async Task LockContractAsync(long contractId)
    {
        var items = await db.ContractItems.Where(x => x.ContractId == contractId).ToListAsync();
        foreach (var item in items) item.PriceLocked = true;
        await db.SaveChangesAsync();
    }

    /// <summary>更新合同明细：数量可改；价格锁定则必须带 reason 显式解锁。</summary>
    public async Task<string?> UpdateItemAsync(long itemId, decimal? quantity, decimal? unitPrice, string? reason)
    {
        var item = await db.ContractItems.FirstOrDefaultAsync(x => x.ItemId == itemId);
        if (item == null) return "明细不存在";
        if (quantity.HasValue) item.Quantity = quantity.Value;

        if (unitPrice.HasValue && unitPrice.Value != item.UnitPrice)
        {
            if (item.PriceLocked && string.IsNullOrWhiteSpace(reason))
                return "定价已锁定：改价需提供解锁原因（可能造成报价与订单价格差异）";
            if (item.PriceLocked)
            {
                db.PriceUnlockLogs.Add(new CrmPriceUnlockLog
                {
                    ContractId = item.ContractId, ItemId = item.ItemId,
                    OldUnitPrice = item.UnitPrice, NewUnitPrice = unitPrice.Value,
                    OperatorId = CurrentUserId, OperatorName = CurrentUserName,
                    Reason = reason!.Trim(), CreatedAt = DateTime.UtcNow,
                });
                item.PriceLocked = false;
            }
            item.UnitPrice = unitPrice.Value;
        }
        item.Amount = item.Quantity * item.UnitPrice;
        await db.SaveChangesAsync();

        var contract = await db.Contracts.FindAsync(item.ContractId);
        if (contract != null)
        {
            contract.TotalAmount = await db.ContractItems
                .Where(x => x.ContractId == contract.ContractId).SumAsync(x => x.Amount);
            contract.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        return null;
    }

    public async Task<List<CrmPriceUnlockLog>> GetUnlockLogsAsync(long contractId) =>
        await db.PriceUnlockLogs.AsNoTracking()
            .Where(x => x.ContractId == contractId).OrderBy(x => x.CreatedAt).ToListAsync();
}
