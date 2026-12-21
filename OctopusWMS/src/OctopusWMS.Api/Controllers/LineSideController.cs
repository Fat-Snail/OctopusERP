using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>YE-35 线边仓触发式补料：min/max 规则 / JIT 工单 / 扫位扫料配送。</summary>
[Authorize]
[ApiController]
[Route("api/line-side")]
public class LineSideController(LineSideService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet("rules")]
    public async Task<IActionResult> Rules([FromQuery] long? warehouseId)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetRulesAsync(warehouseId) });

    [HttpPost("rules")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> UpsertRule([FromBody] UpsertLineSideRuleRequest req)
    {
        var (rule, error) = await svc.UpsertRuleAsync(req, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "线边规则已保存", data = rule });
    }

    [HttpPost("check-triggers")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> CheckTriggers([FromQuery] long? warehouseId)
        => Ok(new { code = 200, msg = "ok", data = await svc.CheckTriggersAsync(warehouseId) });

    [HttpGet("jit")]
    public async Task<IActionResult> JitList([FromQuery] long? warehouseId, [FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetJitListAsync(warehouseId, status) });

    [HttpPost("jit/manual")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> TriggerManual([FromBody] ManualJitRequest req)
    {
        var (jit, error) = await svc.TriggerManualAsync(req.RuleId, req.Quantity, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "补料工单已触发", data = jit });
    }

    [HttpPost("jit/{id:long}/deliver")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Deliver(long id, [FromBody] JitDeliverRequest req)
    {
        var (jit, error) = await svc.DeliverAsync(id, req.LocationCode, req.MaterialCode, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "补料完成，主库扣减线边增加", data = jit });
    }

    [HttpPost("jit/{id:long}/cancel")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Cancel(long id)
    {
        var (jit, error) = await svc.CancelAsync(id);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已取消", data = jit });
    }
}

public sealed record ManualJitRequest(long RuleId, decimal? Quantity = null);
public sealed record JitDeliverRequest(string LocationCode, string MaterialCode);