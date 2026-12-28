using Microsoft.EntityFrameworkCore;
using OctopusCommon.Services;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Services;

/// <summary>
/// 供 WMS 库存查询反查订单锁库：按 SKU + 仓库汇总持有量，并下钻到订单、归属公司与销售人员。
/// 仅返回 status=held 的凭证；服务间调用使用 HMAC 签名，不经过用户令牌。
/// </summary>
public class OrderLockWmsQueryService(OmsDbContext db, UmcUserService? umc = null)
{
    public static string Key(string sku, string warehouseCode) => $"{sku}|{warehouseCode}";

    public async Task<Dictionary<string, int>> GetSummaryAsync(IEnumerable<WmsLockKey> keys)
    {
        var wanted = keys
            .Where(k => !string.IsNullOrWhiteSpace(k.Sku) && !string.IsNullOrWhiteSpace(k.WarehouseCode))
            .Select(k => (Sku: k.Sku.Trim(), Wh: k.WarehouseCode.Trim()))
            .Distinct().ToHashSet();
        if (wanted.Count == 0) return new Dictionary<string, int>();

        var rows = await (from l in db.OrderLocks
                          where l.Status == "held"
                          select new { l.ChannelSkuCode, l.WarehouseCode, l.Quantity }).ToListAsync();
        return rows
            .Where(r => wanted.Contains((r.ChannelSkuCode.Trim(), r.WarehouseCode.Trim())))
            .GroupBy(r => Key(r.ChannelSkuCode.Trim(), r.WarehouseCode.Trim()))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
    }

    public async Task<WmsOrderLockDetailDto> GetDetailAsync(string sku, string warehouseCode)
    {
        var s = sku.Trim(); var wh = warehouseCode.Trim();
        var raw = await (from l in db.OrderLocks
                         join o in db.Orders on l.OrderId equals o.OrderId
                         join sh in db.Shops on o.ShopId equals sh.ShopId into shs
                         from sh in shs.DefaultIfEmpty()
                         where l.Status == "held" && l.ChannelSkuCode == s && l.WarehouseCode == wh
                         orderby l.LockedAt descending, l.LockId descending
                         select new { l, o, ShopName = sh != null ? sh.ShopName : "" }).ToListAsync();

        var users = umc is null
            ? new Dictionary<long, UmcUserSnapshot>()
            : (await umc.GetBatchAsync(raw.Select(x => x.o.CreatedBy))).ToDictionary(u => u.UserId);
        var lineages = await db.OrderLineages.ToListAsync();
        var groupByOp = lineages.Where(g => !string.IsNullOrWhiteSpace(g.OperationId))
            .GroupBy(g => g.OperationId).ToDictionary(g => g.Key, g => g.First().GroupNo);

        var rows = raw.Select(x =>
        {
            users.TryGetValue(x.o.CreatedBy, out var u);
            return new WmsOrderLockRow(
                x.l.LockId, x.l.OrderId, x.l.OrderNo, x.o.CustomerName, x.ShopName,
                x.l.ChannelSkuCode, x.l.WarehouseCode, x.l.Quantity,
                x.l.LockedAt, x.l.ExpiresAt, x.o.Status,
                u is null ? string.Empty : (string.IsNullOrWhiteSpace(u.NickName) ? u.UserName : u.NickName),
                u?.CompanyName ?? string.Empty,
                u?.DeptName ?? string.Empty,
                x.l.SourceOperationId != null && groupByOp.TryGetValue(x.l.SourceOperationId, out var gno) ? gno : null);
        }).ToList();

        return new WmsOrderLockDetailDto(s, wh, rows.Sum(r => r.Quantity), rows);
    }
}

public sealed record WmsLockKey(string Sku, string WarehouseCode);
public sealed record WmsOrderLockRow(
    long LockId, long OrderId, string OrderNo, string CustomerName, string ShopName,
    string ChannelSkuCode, string WarehouseCode, int Quantity,
    DateTime LockedAt, DateTime? ExpiresAt, string OrderStatus,
    string SalesName, string OwnerCompany, string OwnerDept, string? GroupNo);
public sealed record WmsOrderLockDetailDto(
    string Sku, string WarehouseCode, int TotalQuantity, List<WmsOrderLockRow> Rows);
