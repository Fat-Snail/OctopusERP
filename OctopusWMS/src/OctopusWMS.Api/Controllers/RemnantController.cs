using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>YE-35 余料台账：赋码记账 / 专属货位 / 优先领用查询。</summary>
[Authorize]
[ApiController]
[Route("api/remnant")]
public class RemnantController(RemnantService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? warehouseId, [FromQuery] string? status, [FromQuery] string? materialCode)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetListAsync(warehouseId, status, materialCode) });

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        var remnant = await svc.GetAsync(id);
        return remnant is null
            ? Ok(new { code = 404, msg = "余料不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data = remnant });
    }

    [HttpPost]
    [RequirePermission(WmsPermissions.ProductionManage)]
    public async Task<IActionResult> Create([FromBody] CreateRemnantRequest req)
    {
        var (remnant, error) = await svc.CreateAsync(req, UserId);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "余料已赋码记账", data = remnant });
    }
}