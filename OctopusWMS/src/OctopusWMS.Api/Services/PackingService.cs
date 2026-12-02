using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public record PackingItemRequest(
    string BoxNo, long PlmProductId, string ProductName, string ProductCode,
    decimal Quantity, decimal GrossWeight, decimal NetWeight);

public record PackingListRequest(
    long? HeadwayShipmentId, long WarehouseId, string? ContainerNo,
    string? Remark, IReadOnlyList<PackingItemRequest> Items);

public record ReceiveBoxRequest(long AsnId, string BoxNo);

public record BillRequest(
    string BlNo, string BlType, long? HeadwayShipmentId, string? Carrier,
    string? Shipper, string? Consignee, DateTime? IssueAt, string? Remark);

/// <summary>
/// CB-08 装箱单与提单：按箱维护 SKU 明细，按箱收货回写 ASN 实收量（不直接写库存，
/// 过账仍由 ASN 差异确认流程负责）。
/// </summary>
public class PackingService(WmsDbContext db)
{
    public async Task<object> GetListsAsync()
    {
        var rows = await db.PackingLists.Include(x => x.Items).OrderByDescending(x => x.PackingListId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<object> GetBillsAsync()
    {
        var rows = await db.BillOfLadings.OrderByDescending(x => x.BillId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsPackingList? List, string? Error)> CreateAsync(PackingListRequest req)
    {
        if (req.Items.Count == 0) return (null, "装箱明细不能为空");
        var no = $"PL-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}";
        var list = new WmsPackingList
        {
            PackingListNo = no, HeadwayShipmentId = req.HeadwayShipmentId,
            WarehouseId = req.WarehouseId, ContainerNo = req.ContainerNo,
            PackageCount = req.Items.Select(x => x.BoxNo).Distinct().Count(),
            GrossWeight = req.Items.Sum(x => x.GrossWeight),
            Volume = 0m, Remark = req.Remark, CreatedAt = DateTime.UtcNow,
            Items = req.Items.Select(x => new WmsPackingItem
            {
                BoxNo = x.BoxNo, PlmProductId = x.PlmProductId, ProductName = x.ProductName,
                ProductCode = x.ProductCode, Quantity = x.Quantity,
                GrossWeight = x.GrossWeight, NetWeight = x.NetWeight,
            }).ToList(),
        };
        db.PackingLists.Add(list);
        await db.SaveChangesAsync();
        return (list, null);
    }

    /// <summary>按箱收货：把该箱明细累加到 ASN 对应 SKU 的实收量；箱号不存在则拒绝。</summary>
    public async Task<(object? Result, string? Error)> ReceiveBoxAsync(long packingListId, ReceiveBoxRequest req)
    {
        var list = await db.PackingLists.Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.PackingListId == packingListId);
        if (list is null) return (null, "装箱单不存在");
        var boxItems = list.Items.Where(x => x.BoxNo == req.BoxNo).ToList();
        if (boxItems.Count == 0) return (null, $"箱号 {req.BoxNo} 不在装箱单 {list.PackingListNo} 中");

        var asn = await db.Asns.Include(x => x.Items).FirstOrDefaultAsync(x => x.AsnId == req.AsnId);
        if (asn is null) return (null, "ASN 不存在");
        var updated = new List<object>();
        foreach (var boxItem in boxItems)
        {
            var asnItem = asn.Items.FirstOrDefault(x => x.ProductCode == boxItem.ProductCode)
                ?? asn.Items.FirstOrDefault(x => x.PlmProductId == boxItem.PlmProductId && x.ProductName == boxItem.ProductName);
            if (asnItem is null) return (null, $"ASN 未包含商品 {boxItem.ProductCode}，无法按箱收货");
            asnItem.ReceivedQty += boxItem.Quantity;
            boxItem.ReceivedQty = boxItem.Quantity;
            updated.Add(new { boxItem.ProductCode, boxItem.Quantity, asnItem.ReceivedQty });
        }
        await db.SaveChangesAsync();
        return (new { packingListNo = list.PackingListNo, boxNo = req.BoxNo, lines = updated }, null);
    }

    public async Task<(WmsBillOfLading? Bill, string? Error)> CreateBillAsync(BillRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.BlNo)) return (null, "提单号不能为空");
        if (await db.BillOfLadings.AnyAsync(x => x.BlNo == req.BlNo)) return (null, "提单号已存在");
        var bill = new WmsBillOfLading
        {
            BlNo = req.BlNo.Trim(), BlType = string.IsNullOrWhiteSpace(req.BlType) ? "MBL" : req.BlType.Trim().ToUpperInvariant(),
            HeadwayShipmentId = req.HeadwayShipmentId, Carrier = req.Carrier, Shipper = req.Shipper,
            Consignee = req.Consignee, IssueAt = req.IssueAt, Status = "issued",
            Remark = req.Remark, CreatedAt = DateTime.UtcNow,
        };
        db.BillOfLadings.Add(bill);
        await db.SaveChangesAsync();
        return (bill, null);
    }
}
