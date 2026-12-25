using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/warehouse")]
public class WarehouseController(WarehouseService svc) : ControllerBase
{
    /// <summary>阶段 1：能力目录（能力项 / 仓型→能力映射 / 补货目标优先级）。</summary>
    [HttpGet("capabilities")]
    public IActionResult Capabilities()
    {
        var data = svc.GetCapabilityCatalog();
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? keyword, [FromQuery] string? status,
        [FromQuery] string? warehouseType, [FromQuery] string? countryCode, [FromQuery] string? rules = null)
    {
        var data = await svc.GetListAsync(keyword, status, warehouseType, countryCode, rules);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(long id)
    {
        var data = await svc.GetByIdAsync(id);
        if (data is null) return Ok(new { code = 404, msg = "仓库不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost]
    [RequirePermission(WmsPermissions.MasterManage)]
    public async Task<IActionResult> Create([FromBody] WmsWarehouse req)
    {
        var (data, error) = await svc.CreateAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "创建成功", data });
    }

    [HttpPut]
    [RequirePermission(WmsPermissions.MasterManage)]
    public async Task<IActionResult> Update([FromBody] WmsWarehouse req)
    {
        var (data, error) = await svc.UpdateAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        if (data is null) return Ok(new { code = 404, msg = "仓库不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data });
    }

    [HttpDelete("{id}")]
    [RequirePermission(WmsPermissions.MasterManage)]
    public async Task<IActionResult> Delete(long id)
    {
        var ok = await svc.DeleteAsync(id);
        return Ok(new { code = ok ? 200 : 404, msg = ok ? "删除成功" : "仓库不存在", data = (object?)null });
    }
}
