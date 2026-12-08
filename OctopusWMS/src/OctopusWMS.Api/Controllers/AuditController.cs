using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-39 审计检索与统一域事件（跨境异常告警中心）。</summary>
[Authorize]
[ApiController]
[Route("api/audit")]
public class AuditController(WmsAuditService svc) : ControllerBase
{
    [HttpGet("events")]
    public async Task<IActionResult> Events([FromQuery] string? userId, [FromQuery] string? operation,
        [FromQuery] int? status, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int take = 200)
        => Ok(new { code = 200, msg = "ok", data = await svc.QueryAsync(userId, operation, status, from, to, take) });

    [HttpGet("domain-events")]
    public async Task<IActionResult> DomainEvents([FromQuery] string? eventType, [FromQuery] string? status, [FromQuery] int take = 200)
        => Ok(new { code = 200, msg = "ok", data = await svc.QueryEventsAsync(eventType, status, take) });

    [HttpPost("domain-events")]
    [RequirePermission(WmsPermissions.AuditManage)]
    public async Task<IActionResult> Raise([FromBody] RaiseDomainEventRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.EventType) || string.IsNullOrWhiteSpace(req.RefNo))
            return Ok(new { code = 400, msg = "事件类型与业务单号不能为空", data = (object?)null });
        var data = await svc.RaiseAsync(req.EventType, req.RefType ?? "MANUAL", req.RefNo,
            req.Severity ?? "warning", req.Payload, req.OwnerId);
        return Ok(new { code = 200, msg = "事件已登记", data });
    }

    [HttpPost("domain-events/{id:long}/close")]
    [RequirePermission(WmsPermissions.AuditManage)]
    public async Task<IActionResult> Close(long id, [FromBody] CloseEventRequest? req)
    {
        var ok = await svc.CloseEventAsync(id, req?.Note);
        return ok
            ? Ok(new { code = 200, msg = "事件已关闭", data = (object?)true })
            : Ok(new { code = 404, msg = "事件不存在或已关闭", data = (object?)false });
    }
}

public record RaiseDomainEventRequest(string EventType, string? RefType, string RefNo, string? Severity, object? Payload, long? OwnerId);
public record CloseEventRequest(string? Note);
