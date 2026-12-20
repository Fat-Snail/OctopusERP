using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/outbox")]
public class CrmOutboxController(CrmOutboxService svc) : ControllerBase
{
    [HttpGet]
    [RequirePermission(CrmPermissions.OutboxManage)]
    public async Task<IActionResult> List([FromQuery] string? status = null,
        [FromQuery] int limit = 100, CancellationToken ct = default)
        => Ok(new { code = 200, msg = "ok", data = await svc.ListAsync(status, limit, ct) });

    [HttpPost("{id:long}/retry")]
    [RequirePermission(CrmPermissions.OutboxManage)]
    public async Task<IActionResult> Retry(long id, CancellationToken ct)
    {
        var (message, error) = await svc.RetryAsync(id, ct);
        if (message is null) return Ok(new { code = 404, msg = error, data = (object?)null });
        return Ok(new { code = error is null ? 200 : 400, msg = error ?? "已重新投递", data = message });
    }
}
