using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-29 跨境退货授权 RMA。</summary>
[Authorize]
[ApiController]
[Route("api/rma")]
public class RmaController(RmaService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 50, [FromQuery] string? rules = null)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetListAsync(status, pageNum, pageSize, rules) });

    [HttpPost]
    [RequirePermission(WmsPermissions.RmaManage)]
    public async Task<IActionResult> Create([FromBody] WmsRma req)
    {
        var (rma, error) = await svc.CreateAsync(req);
        return Result((rma, error), "RMA 已创建");
    }

    [HttpPost("{id:long}/appoint")]
    [RequirePermission(WmsPermissions.RmaManage)]
    public async Task<IActionResult> Appoint(long id, [FromBody] AppointRequest req)
    {
        var (rma, error) = await svc.AppointAsync(id, req.At, req.Carrier, req.TrackingNo);
        return Result((rma, error), "退货预约成功");
    }

    [HttpPost("{id:long}/ship")]
    [RequirePermission(WmsPermissions.RmaManage)]
    public async Task<IActionResult> MarkShipped(long id)
    {
        var (rma, error) = await svc.TransitionAsync(id, "shipped");
        return Result((rma, error), "已标记退货寄出");
    }

    [HttpPost("{id:long}/receive")]
    [RequirePermission(WmsPermissions.RmaManage)]
    public async Task<IActionResult> Receive(long id, [FromBody] ReceiveRequest? req)
    {
        var (rma, error) = await svc.ReceiveAsync(id, req?.ReceivedQty);
        return Result((rma, error), "退货已入库（return 库存，非可售）");
    }

    [HttpPost("{id:long}/close")]
    [RequirePermission(WmsPermissions.RmaManage)]
    public async Task<IActionResult> Close(long id)
    {
        var (rma, error) = await svc.TransitionAsync(id, "closed");
        return Result((rma, error), "RMA 已关闭");
    }

    /// <summary>FIX-08：生成退货进口报关单据（draft）。仅 reexport / repair_return 适用。</summary>
    [HttpPost("{id:long}/import-doc")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> GenerateImportDoc(long id)
    {
        var (rma, error) = await svc.GenerateImportDocAsync(id);
        return Result((rma, error), "退货进口报关单据已生成（draft）");
    }

    private IActionResult Result((WmsRma? Rma, string? Error) r, string okMsg)
        => r.Error is not null
            ? Ok(new { code = 400, msg = r.Error, data = (object?)null })
            : Ok(new { code = 200, msg = okMsg, data = r.Rma });

    public record AppointRequest(DateTime At, string? Carrier, string? TrackingNo);
    public record ReceiveRequest(decimal? ReceivedQty);
}
