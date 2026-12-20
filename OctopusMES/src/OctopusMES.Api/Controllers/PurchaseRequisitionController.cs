using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/purchase-requisitions")]
public class PurchaseRequisitionController(PurchaseRequisitionService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 0;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, CancellationToken ct)
        => Ok(new { code = 200, msg = "ok", data = await svc.ListAsync(status, ct) });

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        var data = await svc.GetAsync(id, ct);
        return data is null
            ? Ok(new { code = 404, msg = "采购申请不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPut("{id:long}/submit")]
    [RequirePermission(MesPermissions.PurchaseManage)]
    public async Task<IActionResult> Submit(long id)
    {
        var (data, error) = await svc.SubmitAsync(id);
        return error is null
            ? Ok(new { code = 200, msg = "采购申请已提交", data })
            : Ok(new { code = 400, msg = error, data = (object?)null });
    }

    [HttpPut("{id:long}/approve")]
    [RequirePermission(MesPermissions.PurchaseManage)]
    public async Task<IActionResult> Approve(long id)
    {
        var (data, error) = await svc.ApproveAsync(id);
        return error is null
            ? Ok(new { code = 200, msg = "采购申请已审批", data })
            : Ok(new { code = 400, msg = error, data = (object?)null });
    }

    [HttpPut("{id:long}/reject")]
    [RequirePermission(MesPermissions.PurchaseManage)]
    public async Task<IActionResult> Reject(long id)
    {
        var (data, error) = await svc.RejectAsync(id);
        return error is null
            ? Ok(new { code = 200, msg = "采购申请已驳回", data })
            : Ok(new { code = 400, msg = error, data = (object?)null });
    }

    [HttpPost("{id:long}/convert-to-po")]
    [RequirePermission(MesPermissions.PurchaseManage)]
    public async Task<IActionResult> Convert(long id, [FromBody] ConvertRequisitionRequest req, CancellationToken ct)
    {
        var (data, error) = await svc.ConvertToPurchaseOrderAsync(id, req, UserId, ct);
        return error is null
            ? Ok(new { code = 200, msg = "已生成草稿采购单", data })
            : Ok(new { code = 400, msg = error, data = (object?)null });
    }
}
