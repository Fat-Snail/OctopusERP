using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Controllers;

/// <summary>YE-34 模具台账：归属 / 寿命模次 / 摊销方式（写操作需 mes:tooling:manage）。</summary>
[Authorize]
[ApiController]
[Route("api/tooling")]
public class ToolingController(ToolingService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? keyword, [FromQuery] long? supplierId,
        [FromQuery] string? status, CancellationToken ct)
        => Ok(new { code = 200, msg = "ok", data = await svc.ListAsync(keyword, supplierId, status, ct) });

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id, CancellationToken ct)
    {
        var data = await svc.GetAsync(id, ct);
        return data is null
            ? Ok(new { code = 404, msg = "模具不存在", data = (object?)null })
            : Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost]
    [RequirePermission(MesPermissions.ToolingManage)]
    public async Task<IActionResult> Create([FromBody] ToolingInput input, CancellationToken ct)
    {
        var (data, error) = await svc.CreateAsync(input, UserId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "创建成功", data });
    }

    [HttpPut("{id:long}")]
    [RequirePermission(MesPermissions.ToolingManage)]
    public async Task<IActionResult> Update(long id, [FromBody] ToolingInput input, CancellationToken ct)
    {
        var (data, error) = await svc.UpdateAsync(id, input, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data });
    }
}
