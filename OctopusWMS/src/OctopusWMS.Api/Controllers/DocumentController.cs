using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-38 单据文档中心：统一归档与检索（仿真文件）。</summary>
[Authorize]
[ApiController]
[Route("api/documents")]
public class DocumentController(DocumentService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] string? docType, [FromQuery] string? refNo,
        [FromQuery] string? keyword, [FromQuery] long? ownerId)
        => Ok(new { code = 200, msg = "ok", data = await svc.SearchAsync(docType, refNo, keyword, ownerId) });

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        var doc = await svc.GetAsync(id);
        return doc is null
            ? Ok(new { code = 404, msg = "文档不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data = doc });
    }

    [HttpGet("{id:long}/download")]
    public async Task<IActionResult> Download(long id)
    {
        var (data, error) = await svc.DownloadAsync(id);
        if (error is not null) return Ok(new { code = 404, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost("archive/customs-doc/{docId:long}")]
    [RequirePermission(WmsPermissions.DocumentsManage)]
    public async Task<IActionResult> ArchiveCustomsDoc(long docId) => Result(await svc.ArchiveFromCustomsDocAsync(docId), "已归档报关单据");

    [HttpPost("archive/label/{labelId:long}")]
    [RequirePermission(WmsPermissions.DocumentsManage)]
    public async Task<IActionResult> ArchiveLabel(long labelId) => Result(await svc.ArchiveFromLabelAsync(labelId), "已归档面单");

    [HttpPost("archive/bill/{billId:long}")]
    [RequirePermission(WmsPermissions.DocumentsManage)]
    public async Task<IActionResult> ArchiveBill(long billId) => Result(await svc.ArchiveFromBillOfLadingAsync(billId), "已归档提单");

    [HttpPost("archive/qc")]
    [RequirePermission(WmsPermissions.DocumentsManage)]
    public async Task<IActionResult> ArchiveQc([FromQuery] string qcNo, [FromQuery] string? refNo)
        => Result(await svc.ArchiveQcReportAsync(qcNo, refNo), "已归档质检报告");

    [HttpPost("archive/manual")]
    [RequirePermission(WmsPermissions.DocumentsManage)]
    public async Task<IActionResult> ArchiveManual([FromBody] ManualArchiveRequest req)
        => Result(await svc.ArchiveManualAsync(req.DocNo, req.DocType, req.RefNo, req.FileName, req.FileUrl, req.OwnerId, req.CountryCode), "已归档文档");

    private IActionResult Result((WmsDocument? Doc, string? Error) r, string okMsg)
        => r.Error is not null
            ? Ok(new { code = 400, msg = r.Error, data = (object?)null })
            : Ok(new { code = 200, msg = okMsg, data = r.Doc });
}

public record ManualArchiveRequest(string DocNo, string DocType, string RefNo,
    string? FileName, string? FileUrl, long? OwnerId, string? CountryCode);
