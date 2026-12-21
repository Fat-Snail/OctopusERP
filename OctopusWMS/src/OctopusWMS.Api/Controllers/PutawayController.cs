using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>YE-35 上架任务：推荐库位 + 先扫位再扫料，扫错报警拦截。</summary>
[Authorize]
[ApiController]
[Route("api/putaway")]
public class PutawayController(PutawayService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? warehouseId, [FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetListAsync(warehouseId, status) });

    [HttpPost]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Create([FromBody] CreatePutawayRequest req)
    {
        var (task, error) = await svc.CreateAsync(req, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "上架任务已创建", data = task });
    }

    [HttpPost("{id:long}/scan")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Scan(long id, [FromBody] PutawayScanRequest req)
    {
        var (task, error) = await svc.ScanConfirmAsync(id, req.LocationCode, req.ProductCode, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "上架完成，货与位已绑定", data = task });
    }

    [HttpPost("{id:long}/cancel")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Cancel(long id)
    {
        var (task, error) = await svc.CancelAsync(id);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "已取消", data = task });
    }
}

public sealed record PutawayScanRequest(string LocationCode, string ProductCode);