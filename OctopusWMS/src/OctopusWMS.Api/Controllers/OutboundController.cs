using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusWMS.Api.Filters;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/outbound")]
public class OutboundController(OutboundService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] int pageNum = 1, [FromQuery] int pageSize = 20)
    {
        var data = await svc.GetListAsync(status, pageNum, pageSize);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(long id)
    {
        var data = await svc.GetByIdAsync(id);
        if (data is null) return Ok(new { code = 404, msg = "出库单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost]
    [OperationLog("创建出库单")]
    public async Task<IActionResult> Create([FromBody] WmsOutboundOrder req)
    {
        var data = await svc.CreateAsync(req, UserId);
        return Ok(new { code = 200, msg = "创建成功", data });
    }

    [HttpPut("{id}/ship")]
    [OperationLog("出库发货")]
    public async Task<IActionResult> Ship(long id)
    {
        // CB-20：跨境单缺申报档案时给出明确原因，不静默扣库存。
        var (ok, error, _) = await svc.ValidateDeclarationAsync(id);
        if (!ok) return Ok(new { code = 400, msg = $"申报信息不完整，禁止出库：{error}", data = (object?)null });
        var data = await svc.ShipAsync(id);
        if (data is null) return Ok(new { code = 400, msg = "操作失败（单据不存在或状态非待出库）", data = (object?)null });
        return Ok(new { code = 200, msg = "出库成功", data });
    }

    [HttpGet("{id}/declaration")]
    public async Task<IActionResult> Declaration(long id)
    {
        var (ok, error, snapshot) = await svc.ValidateDeclarationAsync(id);
        if (!ok) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = snapshot });
    }

    [HttpPut("{id}/pack")]
    [OperationLog("打包称重")]
    public async Task<IActionResult> Pack(long id, [FromBody] PackRequest req)
    {
        var (data, error) = await svc.PackAsync(id, req.WeightKg, req.VolumeM3, req.ParcelCount);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "打包称重完成", data });
    }

    [HttpGet("{id}/parcels")]
    public async Task<IActionResult> Parcels(long id)
    {
        var data = await svc.GetParcelsAsync(id);
        if (data is null) return Ok(new { code = 404, msg = "出库单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }
}

public record PackRequest(decimal WeightKg, decimal VolumeM3, int ParcelCount = 1);
