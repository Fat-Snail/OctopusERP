using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

public record AsnReceiveLine(long ItemId, decimal ReceivedQty, decimal DamageQty = 0);

/// <summary>
/// CB-10 ASN 预约到货与差异收货：短装/溢装/破损必须确认后才写库存。
/// </summary>
public class AsnService(WmsDbContext db, StockLedgerService ledger)
{
    public async Task<object> GetListAsync(string? status, long? warehouseId)
    {
        var q = db.Asns.Include(x => x.Items).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(x => x.Status == status.Trim().ToLowerInvariant());
        if (warehouseId.HasValue)
            q = q.Where(x => x.WarehouseId == warehouseId.Value);
        var list = await q.OrderByDescending(x => x.CreatedAt).ToListAsync();
        return new { rows = list, total = list.Count };
    }

    public async Task<WmsAsn?> GetByIdAsync(long id) =>
        await db.Asns.Include(x => x.Items).FirstOrDefaultAsync(x => x.AsnId == id);

    public async Task<List<WmsReceivingDiff>> GetDiffsAsync(long? asnId, string? status)
    {
        var q = db.ReceivingDiffs.AsQueryable();
        if (asnId.HasValue) q = q.Where(x => x.AsnId == asnId.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status.Trim().ToLowerInvariant());
        return await q.OrderByDescending(x => x.CreatedAt).ToListAsync();
    }

    public async Task<WmsAsn> CreateAsync(WmsAsn req)
    {
        req.AsnId = 0;
        req.AsnNo = $"ASN-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpper()}";
        req.Status = "scheduled";
        req.CreatedAt = DateTime.UtcNow;
        if (string.IsNullOrWhiteSpace(req.StockType)) req.StockType = StockTypes.DutyPaid;
        foreach (var item in req.Items) item.ItemId = 0;
        db.Asns.Add(req);
        await db.SaveChangesAsync();
        return req;
    }

    public async Task<(WmsAsn? Asn, string? Error)> ArriveAsync(long id)
    {
        var asn = await db.Asns.FirstOrDefaultAsync(x => x.AsnId == id);
        if (asn is null) return (null, "ASN 不存在");
        if (asn.Status != "scheduled") return (null, "仅预约状态可确认到港");
        asn.Status = "arrived";
        await db.SaveChangesAsync();
        return (asn, null);
    }

    /// <summary>到港后生成入库单，按箱/SKU 核对。</summary>
    public async Task<(WmsAsn? Asn, string? Error)> GenerateInboundAsync(long id, long userId)
    {
        var asn = await db.Asns.Include(x => x.Items).FirstOrDefaultAsync(x => x.AsnId == id);
        if (asn is null) return (null, "ASN 不存在");
        if (asn.Status != "arrived" || asn.InboundOrderId.HasValue) return (null, "ASN 状态不允许生成入库单");

        var order = new WmsInboundOrder
        {
            InboundCode = $"IN-ASN-{asn.AsnNo}",
            InboundType = "asn",
            WarehouseId = asn.WarehouseId,
            StockType = asn.StockType,
            AsnId = asn.AsnId,
            Status = "receiving",
            Remark = $"由 {asn.AsnNo} 生成",
            CreatedBy = userId,
            CreatedAt = DateTime.UtcNow,
            Items = asn.Items.Select(i => new WmsInboundItem
            {
                PlmProductId = i.PlmProductId, ProductName = i.ProductName,
                Spec = i.ProductCode, Unit = "件", ExpectedQty = i.ExpectedQty, ReceivedQty = 0,
            }).ToList(),
        };
        db.InboundOrders.Add(order);
        asn.Status = "receiving";
        await db.SaveChangesAsync();
        asn.InboundOrderId = order.InboundId; // 先落库拿到生成的 ID，再回填 ASN
        await db.SaveChangesAsync();
        return (asn, null);
    }

    /// <summary>登记实收；有差异则挂起等待确认，无差异直接过账。</summary>
    public async Task<(WmsAsn? Asn, string? Error)> ReceiveAsync(long id, IEnumerable<AsnReceiveLine> receipts, long userId = 1)
    {
        var asn = await db.Asns.Include(x => x.Items).FirstOrDefaultAsync(x => x.AsnId == id);
        if (asn is null) return (null, "ASN 不存在");
        if (asn.Status != "receiving") return (null, "仅收货中状态可登记实收");

        var createdDiffs = 0;
        foreach (var line in receipts)
        {
            var item = asn.Items.FirstOrDefault(x => x.ItemId == line.ItemId);
            if (item is null) continue;
            item.ReceivedQty = line.ReceivedQty;
            item.DamageQty = Math.Max(0, line.DamageQty);

            var delta = line.ReceivedQty - item.ExpectedQty;
            if (delta < 0)
            {
                db.ReceivingDiffs.Add(new WmsReceivingDiff { AsnId = id, AsnItemId = item.ItemId, DiffType = "short", DiffQty = -delta, CreatedAt = DateTime.UtcNow });
                createdDiffs++;
            }
            else if (delta > 0)
            {
                db.ReceivingDiffs.Add(new WmsReceivingDiff { AsnId = id, AsnItemId = item.ItemId, DiffType = "over", DiffQty = delta, CreatedAt = DateTime.UtcNow });
                createdDiffs++;
            }
            if (item.DamageQty > 0)
            {
                db.ReceivingDiffs.Add(new WmsReceivingDiff { AsnId = id, AsnItemId = item.ItemId, DiffType = "damage", DiffQty = item.DamageQty, CreatedAt = DateTime.UtcNow });
                createdDiffs++;
            }
        }

        // 新加的差异尚未落库，EF 查询看不到 Added 实体，必须用本地计数判断是否挂起。
        if (createdDiffs == 0)
        {
            // FIX-06：清关未放行的关联头程货，禁止过账入库（登记实收/compute 差异照常）。
            var gateError = await CheckClearanceGateAsync(asn);
            if (gateError is not null) return (null, gateError);
            await PostInventoryAsync(asn, userId);
        }
        await db.SaveChangesAsync();
        return (asn, null);
    }

    /// <summary>确认差异：approved=接受实收，rejected=按预期数量过账。全部处理完后自动过账。</summary>
    public async Task<(WmsReceivingDiff? Diff, string? Error)> ConfirmDiffAsync(long diffId, bool approved, long userId)
    {
        var diff = await db.ReceivingDiffs.FirstOrDefaultAsync(x => x.DiffId == diffId);
        if (diff is null) return (null, "差异记录不存在");
        if (diff.Status != "pending") return (null, "差异已处理");

        // FIX-06：门禁前置——扣关货的任何差异确认都拒绝，且差异单保持 pending，
        // 清关放行后可重试。若放在改状态之后，差异单会变成 confirmed 却无法过账而永久卡死。
        var asn = await db.Asns.Include(x => x.Items).FirstOrDefaultAsync(x => x.AsnId == diff.AsnId);
        if (asn is not null)
        {
            var gateError = await CheckClearanceGateAsync(asn);
            if (gateError is not null) return (null, gateError);
        }

        diff.Status = approved ? "confirmed" : "rejected";
        diff.ConfirmedBy = userId;
        diff.ConfirmedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        var pending = await db.ReceivingDiffs.CountAsync(x => x.AsnId == diff.AsnId && x.Status == "pending");
        if (pending == 0 && asn is not null)
        {
            await PostInventoryAsync(asn, userId);
            await db.SaveChangesAsync();
        }
        return (diff, null);
    }

    /// <summary>
    /// FIX-06：清关门禁。仅当 ASN 关联头程单且该头程单存在清关单时生效——
    /// released 放行入库；detained/returned/destroyed/inspection/declared 一律拒绝过账，
    /// 避免扣关/查验中的货物提前进入可售库存。无清关关联的 ASN（保税入区、国内调拨、
    /// 普通采购）照常收货，不受影响。
    /// </summary>
    private async Task<string?> CheckClearanceGateAsync(WmsAsn asn)
    {
        if (!asn.HeadwayShipmentId.HasValue) return null;

        // 一个头程单可能有多次清关记录，取最新一单判定；没有清关单则不设门禁。
        var clearance = await db.Clearances
            .Where(x => x.HeadwayShipmentId == asn.HeadwayShipmentId.Value)
            .OrderByDescending(x => x.ClearanceId)
            .FirstOrDefaultAsync();
        if (clearance is null) return null;

        var status = (clearance.Status ?? "").Trim().ToLowerInvariant();
        if (status == "released") return null;

        var reason = status switch
        {
            "detained" => "清关扣关中",
            "returned" => "货物已退运",
            "destroyed" => "货物已销毁",
            "inspection" => "海关查验中",
            "declared" => "清关申报中",
            _ => $"清关状态为 {status}",
        };
        return $"{reason}（{clearance.ClearanceNo}），禁止收货入库，须待清关放行后再过账";
    }

    /// <summary>按确认结果回写库存与入库单；仅在无待确认差异时调用。</summary>
    private async Task PostInventoryAsync(WmsAsn asn, long userId = 1)
    {
        var diffs = await db.ReceivingDiffs.Where(x => x.AsnId == asn.AsnId).ToListAsync();
        foreach (var item in asn.Items)
        {
            var qty = item.ReceivedQty - item.DamageQty;
            foreach (var d in diffs.Where(x => x.AsnItemId == item.ItemId && x.Status == "rejected"))
            {
                qty += d.DiffType switch
                {
                    "short" => d.DiffQty,   // 拒绝短装：按预期数量入账
                    "over" => -d.DiffQty,   // 拒绝溢装：超出部分不入账
                    "damage" => d.DiffQty,  // 拒绝破损判定：破损品仍入账
                    _ => 0,
                };
            }
            if (qty <= 0) continue;

            var inv = await ledger.FindAsync(asn.WarehouseId, item.PlmProductId, item.ProductName,
                asn.StockType, createIfMissing: true, productCode: item.ProductCode, unit: "件");
            if (inv is null) continue;
            var (_, error) = await ledger.AdjustAsync(inv, qty, "ASN", asn.AsnNo, "in", userId);
            if (error is not null) continue;
        }

        if (asn.InboundOrderId.HasValue)
        {
            var order = await db.InboundOrders.Include(x => x.Items).FirstOrDefaultAsync(x => x.InboundId == asn.InboundOrderId.Value);
            if (order is not null)
            {
                foreach (var oi in order.Items)
                {
                    var ai = asn.Items.FirstOrDefault(x => x.PlmProductId == oi.PlmProductId && x.ProductName == oi.ProductName);
                    if (ai is not null) oi.ReceivedQty = Math.Max(0, ai.ReceivedQty - ai.DamageQty);
                }
                order.Status = "completed";
                order.ReceivedAt = DateTime.UtcNow;
            }
        }
        asn.Status = "completed";
    }
}
