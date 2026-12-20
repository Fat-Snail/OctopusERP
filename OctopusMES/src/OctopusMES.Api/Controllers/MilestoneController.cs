using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Controllers;

/// <summary>YE-34 采购单交期里程碑：开模→泥样→注塑→上色→组装→包装 分段跟催。</summary>
[Authorize]
[ApiController]
[Route("api/milestone")]
public class MilestoneController(MilestoneService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long purchaseId, CancellationToken ct)
    {
        if (purchaseId <= 0) return Ok(new { code = 400, msg = "purchaseId 必填", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = await svc.ListByPurchaseAsync(purchaseId, ct) });
    }

    [HttpGet("overdue")]
    public async Task<IActionResult> Overdue(CancellationToken ct)
        => Ok(new { code = 200, msg = "ok", data = await svc.ListOverdueAsync(50, ct) });

    [HttpPost]
    [RequirePermission(MesPermissions.MilestoneManage)]
    public async Task<IActionResult> Create([FromQuery] long purchaseId, [FromBody] MilestoneInput input, CancellationToken ct)
    {
        if (purchaseId <= 0) return Ok(new { code = 400, msg = "purchaseId 必填", data = (object?)null });
        var (rows, error) = await svc.CreateAsync(purchaseId, input, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "创建成功", data = rows });
    }

    [HttpPut("{id:long}")]
    [RequirePermission(MesPermissions.MilestoneManage)]
    public async Task<IActionResult> Update(long id, [FromBody] MilestoneInput input, CancellationToken ct)
    {
        var (rows, error) = await svc.UpdateAsync(id, input, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data = rows });
    }
}
