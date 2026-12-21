using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>YE-35 退料闭环：建单核算 / 逐件扫码接收 / 超耗原因闭环 + 余料赋码。</summary>
[Authorize]
[ApiController]
[Route("api/material-return")]
public class MaterialReturnController(MaterialReturnService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? warehouseId, [FromQuery] string? status)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetListAsync(warehouseId, status) });

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        var ret = await svc.GetAsync(id);
        return ret is null
            ? Ok(new { code = 404, msg = "退料单不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data = ret });
    }

    [HttpPost]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Create([FromBody] CreateReturnRequest req)
    {
        var (ret, error) = await svc.CreateAsync(req, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "退料单已创建，应退量已按 BOM 核算", data = ret });
    }

    [HttpPost("{id:long}/scan-receive")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> ScanReceive(long id, [FromBody] ReturnScanRequest req)
    {
        var (ret, error) = await svc.ScanReceiveAsync(id, req.MaterialCode, req.Quantity, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "退料已接收", data = ret });
    }

    [HttpPost("{id:long}/close")]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Close(long id, [FromBody] CloseReturnRequest req)
    {
        var (ret, error, warnings) = await svc.CloseAsync(id, req.Items, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "退料已闭环", data = new { @return = ret, warnings } });
    }
}

public sealed record ReturnScanRequest(string MaterialCode, decimal Quantity);
public sealed record CloseReturnRequest(List<CloseReturnItemInput> Items);