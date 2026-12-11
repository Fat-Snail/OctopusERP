using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

public record GenerateCustomsDocRequest(
    string DocType, long? HeadwayShipmentId, long? OutboundId,
    string CustomsRegime, string DestinationCountry, string? Remark = null);

/// <summary>
/// CB-09 报关报检单据：按出库单/头程单生成报关单、商业发票、装箱单、原产地证快照，
/// 统一归档与检索。申报要素来自 CB-02 商品跨境档案。
/// </summary>
public class CustomsDocumentService(WmsDbContext db)
{
    public static readonly string[] DocTypes =
        ["customs_declaration", "commercial_invoice", "packing_list", "certificate_of_origin"];
    public static readonly string[] Regimes = ["9610", "9710", "9810", "1210"];

    public async Task<object> GetListAsync(string? docType, string? status)
    {
        var q = db.CustomsDocuments.AsQueryable();
        if (!string.IsNullOrWhiteSpace(docType)) q = q.Where(x => x.DocType == docType);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        var rows = await q.OrderByDescending(x => x.DocId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsCustomsDocument? Doc, string? Error)> GenerateAsync(GenerateCustomsDocRequest req)
    {
        var type = req.DocType?.Trim().ToLowerInvariant() ?? "";
        if (!DocTypes.Contains(type)) return (null, $"单据类型必须是 {string.Join("/", DocTypes)}");
        if (!Regimes.Contains(req.CustomsRegime)) return (null, $"监管方式必须是 {string.Join("/", Regimes)}");
        if (req.HeadwayShipmentId is null && req.OutboundId is null) return (null, "必须指定头程单或出库单");

        var lines = new List<object>();
        if (req.OutboundId is not null)
        {
            var order = await db.OutboundOrders.Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.OutboundId == req.OutboundId);
            if (order is null) return (null, "出库单不存在");
            foreach (var item in order.Items)
            {
                var profile = await db.CustomsProducts.FirstOrDefaultAsync(x => x.PlmProductId == item.PlmProductId);
                lines.Add(new
                {
                    item.PlmProductId, item.ProductName, Quantity = item.ShippedQty,
                    HsCode = profile?.HsCode, DeclareNameEn = profile?.DeclareNameEn,
                    DeclareValue = profile?.DeclareValue ?? 0m, GrossWeight = profile?.GrossWeight ?? 0m,
                });
            }
        }
        if (req.HeadwayShipmentId is not null)
        {
            var headway = await db.HeadwayShipments.Include(x => x.Items)
                .FirstOrDefaultAsync(x => x.ShipmentId == req.HeadwayShipmentId);
            if (headway is null) return (null, "头程单不存在");
            foreach (var item in headway.Items)
            {
                var profile = await db.CustomsProducts.FirstOrDefaultAsync(x => x.PlmProductId == item.PlmProductId);
                lines.Add(new
                {
                    item.PlmProductId, item.ProductName, Quantity = item.Quantity,
                    HsCode = profile?.HsCode, DeclareNameEn = profile?.DeclareNameEn,
                    DeclareValue = profile?.DeclareValue ?? 0m, GrossWeight = profile?.GrossWeight ?? 0m,
                });
            }
        }
        if (lines.Count == 0) return (null, "单据明细为空，无法生成");

        var prefix = type switch
        {
            "customs_declaration" => "DEC",
            "commercial_invoice" => "INV",
            "packing_list" => "PL",
            _ => "COO",
        };
        var doc = new WmsCustomsDocument
        {
            DocNo = $"{prefix}-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}",
            DocType = type, HeadwayShipmentId = req.HeadwayShipmentId, OutboundId = req.OutboundId,
            CustomsRegime = req.CustomsRegime, DestinationCountry = req.DestinationCountry,
            DeclareJson = JsonSerializer.Serialize(new
            {
                docType = type, regime = req.CustomsRegime, destinationCountry = req.DestinationCountry,
                lines,
            }),
            Status = "draft", FileUrl = "sim://docs", Remark = req.Remark, CreatedAt = DateTime.UtcNow,
        };
        db.CustomsDocuments.Add(doc);
        await db.SaveChangesAsync();
        return (doc, null);
    }

    /// <summary>
    /// FIX-08：退货进口报关单据（逆向跨境）。不关联出库/头程单，明细来自 RMA 申报快照。
    /// 状态恒为 draft——真正的清关放行需对接关务系统（阶段 2），绝不伪造 cleared 状态。
    /// 幂等：同一 RMA 已生成过则直接返回原单据。
    /// </summary>
    public async Task<WmsCustomsDocument> GenerateReturnImportAsync(WmsRma rma)
    {
        if (rma.ImportCustomsDocId.HasValue)
        {
            var existing = await db.CustomsDocuments.FindAsync(rma.ImportCustomsDocId.Value);
            if (existing is not null) return existing;
        }

        var doc = new WmsCustomsDocument
        {
            DocNo = $"RET-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpper()}",
            DocType = "return_import_declaration",
            CustomsRegime = string.IsNullOrWhiteSpace(rma.CustomsRegime) ? "9610" : rma.CustomsRegime,
            DestinationCountry = rma.ReturnCountryCode ?? "CN",
            DeclareJson = JsonSerializer.Serialize(new
            {
                docType = "return_import_declaration",
                rmaNo = rma.RmaNo,
                originalOutbound = rma.OriginalOutboundCode,
                lines = new[]
                {
                    new
                    {
                        rma.ProductName, rma.SkuCode, rma.PlmProductId,
                        Quantity = rma.Quantity, HsCode = rma.HsCode,
                        DeclareValue = rma.DeclaredValue ?? 0m, Currency = rma.Currency ?? "USD",
                    },
                },
            }),
            Status = "draft",
            Remark = $"FIX-08 退货进口报关（RMA {rma.RmaNo}）",
            CreatedAt = DateTime.UtcNow,
        };
        db.CustomsDocuments.Add(doc);
        await db.SaveChangesAsync();
        rma.ImportCustomsDocId = doc.DocId;
        await db.SaveChangesAsync();
        return doc;
    }

    /// <summary>归档单据（归档后不可再修改申报快照）。</summary>
    public async Task<(WmsCustomsDocument? Doc, string? Error)> ArchiveAsync(long docId)
    {
        var doc = await db.CustomsDocuments.FindAsync(docId);
        if (doc is null) return (null, "单据不存在");
        if (doc.Status == "archived") return (null, "单据已归档");
        doc.Status = "archived";
        doc.ArchivedAt = DateTime.UtcNow;
        doc.FileUrl = $"sim://docs/{doc.DocNo}";
        await db.SaveChangesAsync();
        return (doc, null);
    }
}
