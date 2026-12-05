using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>OMS → WMS 售后联动载荷（CB-32）。AfterSaleNo 为幂等键。</summary>
public record AfterSaleWebhook(
    string AfterSaleNo, string AfterSaleType, string? SkuCode, long? PlmProductId,
    decimal Quantity, string WarehouseCode, string? Note);

/// <summary>
/// CB-32 平台退款/换货/补发联动：接收 OMS 售后完成事件，按 AfterSaleNo 幂等，
/// 通过 InventoryService.AdjustAsync（走 ledger 留流水）调整 WMS 库存：
/// 退货回补（in）/ 换货补发扣减（out）/ 纯退款（none）。
/// </summary>
public class AfterSaleSyncService(WmsDbContext db, InventoryService inventory)
{
    public async Task<object> GetListAsync()
        => await db.AfterSaleSyncs.OrderByDescending(x => x.CreatedAt).ToListAsync();

    public async Task<(WmsAfterSaleSync? Row, bool Created, string? Error)> ReceiveAsync(AfterSaleWebhook req)
    {
        if (string.IsNullOrWhiteSpace(req.AfterSaleNo)) return (null, false, "售后单号不能为空");
        var no = req.AfterSaleNo.Trim();
        if (await db.AfterSaleSyncs.AnyAsync(x => x.AfterSaleNo == no))
            return (await db.AfterSaleSyncs.FirstAsync(x => x.AfterSaleNo == no), false, null); // 幂等

        var direction = req.AfterSaleType switch
        {
            "return" => "in",
            "exchange" or "supplement" => "out",
            _ => "none",
        };
        var row = new WmsAfterSaleSync
        {
            AfterSaleNo = no, AfterSaleType = req.AfterSaleType, SkuCode = req.SkuCode,
            PlmProductId = req.PlmProductId, Quantity = req.Quantity,
            Direction = direction, CreatedAt = DateTime.UtcNow,
        };

        if (direction != "none" && req.Quantity > 0)
        {
            var inv = await FindInventoryAsync(req);
            if (inv is null)
            {
                row.Status = "skipped";
                row.Error = "未找到匹配的 WMS 库存（仓库/SKU）";
            }
            else
            {
                var delta = direction == "in" ? req.Quantity : -req.Quantity;
                var adjusted = await inventory.AdjustAsync(inv.InventoryId, delta,
                    $"CB-32 售后联动 {no}（{req.AfterSaleType}）");
                if (adjusted is null)
                {
                    row.Status = "failed";
                    row.Error = "库存调整失败（可能超出可用量或 ledger 拒绝）";
                }
                else row.AdjustedQty = delta;
            }
        }
        db.AfterSaleSyncs.Add(row);
        await db.SaveChangesAsync();
        return (row, true, null);
    }

    private async Task<WmsInventory?> FindInventoryAsync(AfterSaleWebhook req)
    {
        var q = db.Inventories.AsQueryable();
        if (!string.IsNullOrWhiteSpace(req.WarehouseCode))
        {
            var wh = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseCode == req.WarehouseCode.Trim());
            if (wh is not null) q = q.Where(x => x.WarehouseId == wh.WarehouseId);
        }
        if (req.PlmProductId.HasValue)
            q = q.Where(x => x.PlmProductId == req.PlmProductId);
        else if (!string.IsNullOrWhiteSpace(req.SkuCode))
            q = q.Where(x => x.ProductCode == req.SkuCode!.Trim());
        return await q.FirstOrDefaultAsync();
    }
}
