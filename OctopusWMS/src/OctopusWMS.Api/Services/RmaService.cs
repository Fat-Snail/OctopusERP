using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// CB-29 跨境退货授权：RMA 生命周期 + 复用入库单做退货入库（StockType=return）。
/// 退货入库不计入可售，后续由 CB-30 质检分级决定二次上架去向。
/// </summary>
public class RmaService(WmsDbContext db, InboundService inbound, CustomsDocumentService customsDocs, WmsOutboxService outbox)
{
    private static readonly string[] AllowedTransitions =
        ["estimated", "appointed", "shipped", "receiving", "received", "closed"];

    // FIX-08：四类退货模型 + 税务处理口径（保守默认 local_return / none）
    public static readonly string[] ReturnModes =
        ["local_return", "refund_only", "reexport", "repair_return"];
    public static readonly string[] TaxHandlings =
        ["none", "refund", "exempt", "domestic"];

    public static string NormalizeReturnMode(string? mode)
    {
        var m = mode?.Trim().ToLowerInvariant();
        return ReturnModes.Contains(m ?? "") ? m! : "local_return";
    }

    public static string NormalizeTaxHandling(string? handling)
    {
        var h = handling?.Trim().ToLowerInvariant();
        return TaxHandlings.Contains(h ?? "") ? h! : "none";
    }

    public async Task<object> GetListAsync(string? status, int pageNum, int pageSize, string? rules = null)
    {
        var q = db.Rmas.AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status.Trim().ToLowerInvariant());
        q = WmsFilterSpecs.Apply(q, rules);
        var total = await q.CountAsync();
        var rows = await q.OrderByDescending(x => x.CreatedAt)
            .Skip((pageNum - 1) * pageSize).Take(pageSize).ToListAsync();
        return new { rows, total };
    }

    public async Task<(WmsRma? rma, string? error)> CreateAsync(WmsRma req, long userId = 1)
    {
        if (req.WarehouseId <= 0) return (null, "仓库不能为空");
        if (req.Quantity <= 0) return (null, "退货数量必须大于 0");
        if (string.IsNullOrWhiteSpace(req.ProductName)) return (null, "商品名称不能为空");
        // 关联校验：原出库单号若填写，必须真实存在
        if (!string.IsNullOrWhiteSpace(req.OriginalOutboundCode)
            && !await db.OutboundOrders.AnyAsync(x => x.OutboundCode == req.OriginalOutboundCode.Trim()))
            return (null, $"原出库单 {req.OriginalOutboundCode} 不存在");
        var wh = await db.Warehouses.FirstOrDefaultAsync(x => x.WarehouseId == req.WarehouseId);
        if (wh is null) return (null, "仓库不存在");
        if (string.IsNullOrWhiteSpace(req.ReturnCountryCode)) req.ReturnCountryCode = wh.CountryCode;
        if (string.IsNullOrWhiteSpace(req.ReturnAddress))
            req.ReturnAddress = $"{wh.WarehouseName}, {wh.Address ?? wh.CountryCode}";

        // FIX-08：四类退货模型规范化；监管方式仅 9610/9710/9810/1210，非法值回退 9610。
        req.ReturnMode = NormalizeReturnMode(req.ReturnMode);
        req.TaxHandling = NormalizeTaxHandling(req.TaxHandling);
        if (!CustomsDocumentService.Regimes.Contains(req.CustomsRegime))
            req.CustomsRegime = "9610";
        // 申报信息缺省：币种取仓库币种，申报价值取商品名占位为 0（需业务补录，不臆造金额）。
        if (string.IsNullOrWhiteSpace(req.Currency)) req.Currency = wh.CurrencyCode;
        if (req.DeclaredValue is null) req.DeclaredValue = 0m;

        req.RmaNo = $"RMA-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}";
        req.Status = "estimated";
        req.CreatedAt = DateTime.UtcNow;
        db.Rmas.Add(req);
        await db.SaveChangesAsync();
        return (req, null);
    }

    public async Task<(WmsRma? rma, string? error)> TransitionAsync(long id, string toStatus, string? note = null)
    {
        var rma = await db.Rmas.FirstOrDefaultAsync(x => x.RmaId == id);
        if (rma is null) return (null, "RMA 不存在");
        if (!AllowedTransitions.Contains(toStatus)) return (null, $"非法状态 {toStatus}");
        if (toStatus == "closed") rma.ClosedAt = DateTime.UtcNow;
        rma.Status = toStatus;
        if (!string.IsNullOrWhiteSpace(note)) rma.Note = note;
        await db.SaveChangesAsync();
        return (rma, null);
    }

    public async Task<(WmsRma? rma, string? error)> AppointAsync(long id, DateTime at, string? carrier, string? trackingNo)
    {
        var (rma, error) = await TransitionAsync(id, "appointed");
        if (error != null || rma is null) return (rma, error);
        rma.AppointmentAt = at;
        rma.Carrier = carrier;
        rma.ReturnTrackingNo = trackingNo;
        await db.SaveChangesAsync();
        return (rma, null);
    }

    /// <summary>
    /// FIX-08：生成退货进口报关单据（draft，不伪造清关状态）。幂等。
    /// 仅 reexport / repair_return 需要进口报关；其余退货方式拒绝。
    /// </summary>
    public async Task<(WmsRma? rma, string? error)> GenerateImportDocAsync(long id)
    {
        var rma = await db.Rmas.FirstOrDefaultAsync(x => x.RmaId == id);
        if (rma is null) return (null, "RMA 不存在");
        if (rma.ReturnMode is not ("reexport" or "repair_return"))
            return (null, $"退货方式 {rma.ReturnMode} 无需进口报关");
        await customsDocs.GenerateReturnImportAsync(rma);
        return (rma, null);
    }

    /// <summary>
    /// 退货入库：复用 InboundService 生成入库单并过账到 return 库存（非可售）。
    /// 幂等：已生成入库单的 RMA 不再重复创建。
    /// FIX-08：refund_only（仅退款）不入库；其它按 return 库存处理。
    /// </summary>
    public async Task<(WmsRma? rma, string? error)> ReceiveAsync(long id, decimal? receivedQty = null, long userId = 1)
    {
        var rma = await db.Rmas.FirstOrDefaultAsync(x => x.RmaId == id);
        if (rma is null) return (null, "RMA 不存在");
        if (!string.IsNullOrWhiteSpace(rma.InboundCode)) return (rma, null); // 幂等
        if (rma.Status is "received" or "closed") return (null, "RMA 已完成入库");
        // FIX-08：仅退款无实物退货，不生成入库单、不进 return 库存。
        if (rma.ReturnMode == "refund_only")
        {
            rma.Status = "received";
            await db.SaveChangesAsync();
            return (rma, null);
        }

        // 退货地址对应的本地仓即退货入库仓
        var returnedCost = await ResolveReturnedUnitCostAsync(rma);
        var receivingQty = receivedQty ?? rma.Quantity;
        var inboundOrder = await inbound.CreateAsync(new WmsInboundOrder
        {
            InboundType = "return", WarehouseId = rma.WarehouseId, StockType = "return",
            Supplier = rma.Carrier, Remark = $"RMA {rma.RmaNo} 退货入库（原单 {rma.OriginalOutboundCode ?? "—"}）",
            Items = new List<WmsInboundItem>
            {
                new()
                {
                    PlmProductId = rma.PlmProductId, ProductName = rma.ProductName,
                    Spec = rma.SkuCode, ExpectedQty = rma.Quantity,
                    // 收货数量由下一次 InboundService.ReceiveAsync 增量累加，创建时不能预置。
                    ReceivedQty = 0,
                },
            },
        }, userId);

        // 直接确认收货，过账到 return 库存（不进可售）
        var item = inboundOrder.Items.First();
        await inbound.ReceiveAsync(inboundOrder.InboundId,
            [(item.ItemId, receivingQty, null)], userId, returnedCost);

        if (returnedCost > 0 && receivingQty > 0)
        {
            var costMessage = outbox.Add("FIN", "/api/webhook/wms-return-cogs", new
            {
                rmaNo = rma.RmaNo,
                amount = Math.Round(returnedCost * receivingQty, 4),
            });
            await db.SaveChangesAsync();
            await outbox.TryDeliverAsync(costMessage);
        }

        rma.InboundId = inboundOrder.InboundId;
        rma.InboundCode = inboundOrder.InboundCode;
        rma.Status = "received";
        await db.SaveChangesAsync();
        return (rma, null);
    }

    /// <summary>从原销售出库的成本流水恢复该商品的加权出库成本；找不到时按 0 处理，不阻断退货。</summary>
    private async Task<decimal> ResolveReturnedUnitCostAsync(WmsRma rma)
    {
        if (string.IsNullOrWhiteSpace(rma.OriginalOutboundCode)) return 0m;
        var rows = await db.BondedLedgers.AsNoTracking()
            .Where(x => x.RefType == "OUTBOUND" && x.RefNo == rma.OriginalOutboundCode
                        && x.ChangeType == "out" && x.PlmProductId == rma.PlmProductId)
            .Select(x => new { x.Quantity, x.Amount }).ToListAsync();
        var qty = -rows.Sum(x => x.Quantity);
        if (qty <= 0) return 0m;
        return Math.Round(-rows.Sum(x => x.Amount) / qty, 6);
    }
}
