using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// CB-38 单据文档中心：把报关单/面单/提单/质检报告统一归档到一张表，支持按类型、业务单号、关键字检索。
/// 归档按 (RefType, RefNo) 幂等：同一业务单据反复归档不会重复建档。
/// 仿真环境 FileUrl 使用 sim:// 协议，不落真实文件。
/// </summary>
public class DocumentService(WmsDbContext db)
{
    public static readonly string[] DocTypes =
        ["invoice", "packing_list", "customs_declaration", "label", "qc_report", "bill_of_lading", "other"];

    public async Task<object> SearchAsync(string? docType, string? refNo, string? keyword, long? ownerId)
    {
        var q = db.Documents.AsQueryable();
        if (!string.IsNullOrWhiteSpace(docType)) q = q.Where(x => x.DocType == docType.Trim().ToLowerInvariant());
        if (!string.IsNullOrWhiteSpace(refNo)) q = q.Where(x => x.RefNo == refNo.Trim());
        if (ownerId.HasValue) q = q.Where(x => x.OwnerId == ownerId);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var k = keyword.Trim();
            q = q.Where(x => x.DocNo.Contains(k) || x.FileName.Contains(k)
                          || (x.RefNo != null && x.RefNo.Contains(k))
                          || (x.TagsJson != null && x.TagsJson.Contains(k)));
        }
        var rows = await q.OrderByDescending(x => x.DocumentId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    /// <summary>归档一个已存在的报关单到文档中心。</summary>
    public async Task<(WmsDocument? Doc, string? Error)> ArchiveFromCustomsDocAsync(long docId)
    {
        var doc = await db.CustomsDocuments.FindAsync(docId);
        if (doc is null) return (null, "报关单据不存在");
        if (doc.Status != "archived") return (null, "报关单据尚未归档，请先在报关报检栏目归档");
        var type = doc.DocType switch
        {
            "commercial_invoice" => "invoice",
            "packing_list" => "packing_list",
            "certificate_of_origin" => "other",
            _ => "customs_declaration",
        };
        return await UpsertAsync(type, "CUSTOMS_DOC", doc.DocNo, $"{doc.DocNo}.json", doc.FileUrl ?? $"sim://docs/{doc.DocNo}",
            null, null, doc.DestinationCountry, doc.DocNo);
    }

    /// <summary>归档一张国际面单。</summary>
    public async Task<(WmsDocument? Doc, string? Error)> ArchiveFromLabelAsync(long labelId)
    {
        var label = await db.ShippingLabels.FindAsync(labelId);
        if (label is null) return (null, "面单不存在");
        return await UpsertAsync("label", "SHIPPING_LABEL", label.LabelNo, $"{label.LabelNo}.pdf",
            label.LabelUrl, null, null, label.DestinationCountry, label.LabelNo);
    }

    /// <summary>归档一份提单/装箱单（按 BlNo）。</summary>
    public async Task<(WmsDocument? Doc, string? Error)> ArchiveFromBillOfLadingAsync(long billId)
    {
        var bl = await db.BillOfLadings.FindAsync(billId);
        if (bl is null) return (null, "提单不存在");
        return await UpsertAsync("bill_of_lading", "BILL_OF_LADING", bl.BlNo, $"{bl.BlNo}.pdf",
            $"sim://docs/{bl.BlNo}", null, null, null, bl.BlNo);
    }

    /// <summary>归档质检报告（CB-30 质检单），文档号由调用方传入。</summary>
    public async Task<(WmsDocument? Doc, string? Error)> ArchiveQcReportAsync(string qcNo, string? refNo)
    {
        if (string.IsNullOrWhiteSpace(qcNo)) return (null, "质检单号不能为空");
        return await UpsertAsync("qc_report", "QC_ORDER", qcNo, $"{qcNo}.pdf",
            $"sim://docs/{qcNo}", null, null, null, refNo);
    }

    /// <summary>手工归档一个文档条目。</summary>
    public async Task<(WmsDocument? Doc, string? Error)> ArchiveManualAsync(string docNo, string docType, string refNo,
        string? fileName, string? fileUrl, long? ownerId, string? countryCode)
    {
        if (string.IsNullOrWhiteSpace(docNo)) return (null, "文档号不能为空");
        var type = docType?.Trim().ToLowerInvariant() ?? "";
        if (!DocTypes.Contains(type)) return (null, $"文档类型必须是 {string.Join("/", DocTypes)}");
        return await UpsertAsync(type, "MANUAL", docNo.Trim(),
            string.IsNullOrWhiteSpace(fileName) ? $"{docNo}.pdf" : fileName!,
            string.IsNullOrWhiteSpace(fileUrl) ? $"sim://docs/{docNo}" : fileUrl!,
            ownerId, null, countryCode, refNo);
    }

    public async Task<WmsDocument?> GetAsync(long id) => await db.Documents.FindAsync(id);

    /// <summary>下载：仿真环境返回归档 URL，由前端自行打开。</summary>
    public async Task<(WmsDocument? Doc, string? Error)> DownloadAsync(long id)
    {
        var doc = await db.Documents.FindAsync(id);
        return doc is null ? (null, "文档不存在") : (doc, null);
    }

    private async Task<(WmsDocument? Doc, string? Error)> UpsertAsync(string docType, string refType, string docNo,
        string fileName, string fileUrl, long? ownerId, long? warehouseId, string? countryCode, string? refNo)
    {
        var existing = await db.Documents.FirstOrDefaultAsync(x => x.RefType == refType && x.RefNo == refNo);
        if (existing is not null) return (existing, null);
        if (await db.Documents.AnyAsync(x => x.DocNo == docNo))
            return (null, $"文档号 {docNo} 已存在");
        var doc = new WmsDocument
        {
            DocNo = docNo, DocType = docType, RefType = refType, RefNo = refNo,
            FileName = fileName, FileUrl = fileUrl, MimeType = "application/pdf",
            OwnerId = ownerId, WarehouseId = warehouseId, CountryCode = countryCode,
            Status = "archived", ArchivedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
        };
        db.Documents.Add(doc);
        await db.SaveChangesAsync();
        return (doc, null);
    }
}
