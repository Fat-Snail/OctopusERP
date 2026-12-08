using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-27 清关状态机与异常单处理。</summary>
[Authorize]
[ApiController]
[Route("api/customs-clearance")]
public class CustomsClearanceController(CustomsClearanceService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetListAsync(status) });

    [HttpPost]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> Create([FromBody] CreateClearanceRequest req)
    {
        var (data, error) = await svc.CreateAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "清关单已创建", data });
    }

    [HttpPut("{clearanceId:long}/status")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> Transition(long clearanceId, [FromBody] ClearanceTransitionRequest req)
    {
        var (data, error) = await svc.TransitionAsync(clearanceId, req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "清关状态已更新", data });
    }

    [HttpGet("exceptions")]
    public async Task<IActionResult> Exceptions([FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetExceptionsAsync(status) });

    [HttpPut("exceptions/{exceptionId:long}/resolve")]
    [RequirePermission(WmsPermissions.CustomsManage)]
    public async Task<IActionResult> Resolve(long exceptionId, [FromBody] ResolveClearanceExceptionRequest req)
    {
        var (data, error) = await svc.ResolveAsync(exceptionId, req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "异常已处理", data });
    }
}
