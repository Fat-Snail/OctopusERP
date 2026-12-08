using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-09 报关报检单据：生成、归档、检索与下载（仿真文件）。</summary>
[Authorize]
[ApiController]
[Route("api/customs-documents")]
public class CustomsDocumentController(CustomsDocumentService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? docType, [FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetListAsync(docType, status) });

    [HttpPost("generate")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> Generate([FromBody] GenerateCustomsDocRequest req)
    {
        var (data, error) = await svc.GenerateAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "单据已生成", data });
    }

    [HttpPost("{docId:long}/archive")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> Archive(long docId)
    {
        var (data, error) = await svc.ArchiveAsync(docId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "单据已归档", data });
    }
}
