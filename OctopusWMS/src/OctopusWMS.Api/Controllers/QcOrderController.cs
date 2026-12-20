using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-30 退货质检分级与二次上架。</summary>
[Authorize]
[ApiController]
[Route("api/qc-orders")]
public class QcOrderController(QcService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetListAsync(status) });

    [HttpPost]
    [RequirePermission(WmsPermissions.QcManage)]
    public async Task<IActionResult> Create([FromBody] CreateQcRequest req)
    {
        var (data, error) = await svc.CreateAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "质检单已创建", data });
    }

    [HttpPut("{id:long}/grade")]
    [RequirePermission(WmsPermissions.QcManage)]
    public async Task<IActionResult> Grade(long id, [FromBody] GradeRequest req)
        => Result(await svc.GradeAsync(id, req.Grade, req.Note), "分级完成，库存已回写");

    [HttpPut("{id:long}/relist")]
    [RequirePermission(WmsPermissions.QcManage)]
    public async Task<IActionResult> Relist(long id)
        => Result(await svc.RelistAsync(id), "二次上架完成");

    /// <summary>采购来料质检结果：传入合格/不合格数量，联动待检→可售/不良品库存。</summary>
    [HttpPut("{id:long}/incoming-result")]
    [RequirePermission(WmsPermissions.QcManage)]
    public async Task<IActionResult> IncomingResult(long id, [FromBody] IncomingResultRequest req)
        => Result(await svc.CompleteIncomingAsync(id, req.AcceptedQty, req.RejectedQty, req.Note),
            "来料质检完成，库存已按结果处置");

    private IActionResult Result((WmsQcOrder? Order, string? Error) r, string okMsg)
        => r.Error is not null
            ? Ok(new { code = 400, msg = r.Error, data = (object?)null })
            : Ok(new { code = 200, msg = okMsg, data = r.Order });
}

public record GradeRequest(string Grade, string? Note);
public record IncomingResultRequest(decimal AcceptedQty, decimal RejectedQty, string? Note);
