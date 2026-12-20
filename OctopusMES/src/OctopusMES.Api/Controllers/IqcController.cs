using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Controllers;

/// <summary>YE-34 来料检验（IQC）：抽检、不良类型（刮花/色差/烫金偏移）与处置。</summary>
[Authorize]
[ApiController]
[Route("api/iqc")]
public class IqcController(IqcService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? supplierId, [FromQuery] long? purchaseId,
        [FromQuery] string? disposition, [FromQuery] string? keyword, CancellationToken ct)
        => Ok(new { code = 200, msg = "ok", data = await svc.ListAsync(supplierId, purchaseId, disposition, keyword, ct) });

    [HttpGet("exceptions")]
    public async Task<IActionResult> Exceptions(CancellationToken ct)
        => Ok(new { code = 200, msg = "ok", data = await svc.PendingExceptionsAsync(50, ct) });

    [HttpPost]
    [RequirePermission(MesPermissions.IqcManage)]
    public async Task<IActionResult> Create([FromBody] IqcInput input, CancellationToken ct)
    {
        var (data, error) = await svc.CreateAsync(input, UserId, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "检验已登记", data });
    }

    [HttpPut("{id:long}")]
    [RequirePermission(MesPermissions.IqcManage)]
    public async Task<IActionResult> Update(long id, [FromBody] IqcInput input, CancellationToken ct)
    {
        var (data, error) = await svc.UpdateAsync(id, input, ct);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data });
    }
}
