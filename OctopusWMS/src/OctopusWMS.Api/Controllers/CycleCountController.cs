using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>YE-35 ABC 循环盘点与差异闭环：任务 / 实盘 / 差异原因 / 调整单过账 / 连续差异预警。</summary>
[Authorize]
[ApiController]
[Route("api/cycle-count")]
public class CycleCountController(CycleCountService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? warehouseId, [FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetListAsync(warehouseId, status) });

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        var count = await svc.GetAsync(id);
        return count is null
            ? Ok(new { code = 404, msg = "盘点任务不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data = count });
    }

    [HttpPost("generate")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Generate([FromBody] GenerateCountRequest req)
    {
        var (count, error) = await svc.GenerateAsync(req, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "盘点任务已生成", data = count });
    }

    [HttpPost("{id:long}/submit")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Submit(long id, [FromBody] SubmitCountRequest req)
    {
        var (count, error) = await svc.SubmitCountAsync(id, req.Items, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "实盘已录入", data = count });
    }

    [HttpPost("{id:long}/confirm-diff")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> ConfirmDiff(long id, [FromBody] ConfirmDiffRequest req)
    {
        var (count, adjust, error) = await svc.ConfirmDiffAsync(id, req.Items, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "差异已确认，调整单已生成", data = new { count, adjust } });
    }

    [HttpGet("adjusts")]
    public async Task<IActionResult> Adjusts([FromQuery] long? warehouseId, [FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetAdjustsAsync(warehouseId, status) });

    [HttpGet("adjusts/{id:long}")]
    public async Task<IActionResult> Adjust(long id)
    {
        var adjust = await svc.GetAdjustAsync(id);
        return adjust is null
            ? Ok(new { code = 404, msg = "调整单不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data = adjust });
    }

    [HttpPost("adjusts/{id:long}/apply")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Apply(long id)
    {
        var (adjust, error) = await svc.ApplyAdjustAsync(id, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "调整单已过账，盘点当日闭环", data = adjust });
    }

    [HttpGet("repeat-alerts")]
    public async Task<IActionResult> RepeatAlerts([FromQuery] long? warehouseId, [FromQuery] int days = 30)
        => Ok(new { code = 200, msg = "ok", data = await svc.RepeatDiffAlertsAsync(warehouseId, days) });
}

public sealed record SubmitCountRequest(List<CountItemInput> Items);
public sealed record ConfirmDiffRequest(List<DiffReasonInput> Items);