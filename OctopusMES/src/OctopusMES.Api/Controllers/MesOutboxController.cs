using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/outbox")]
public class MesOutboxController(MesOutboxService svc) : ControllerBase
{
    [HttpGet]
    [RequirePermission(MesPermissions.OutboxManage)]
    public async Task<IActionResult> List([FromQuery] string? status = null,
        [FromQuery] int limit = 100, CancellationToken ct = default)
        => Ok(new { code = 200, msg = "ok", data = await svc.ListAsync(status, limit, ct) });

    [HttpPost("{id:long}/retry")]
    [RequirePermission(MesPermissions.OutboxManage)]
    public async Task<IActionResult> Retry(long id, CancellationToken ct)
    {
        var (message, error) = await svc.RetryAsync(id, ct);
        if (message is null) return Ok(new { code = 404, msg = error, data = (object?)null });
        return Ok(new { code = error is null ? 200 : 400, msg = error ?? "已重新投递", data = message });
    }
}
