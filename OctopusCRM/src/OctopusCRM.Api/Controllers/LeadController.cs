using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusCRM.Api.Services;
using System.Security.Claims;

namespace OctopusCRM.Api.Controllers;

[ApiController]
[Route("api/lead")]
[Authorize]
public class LeadController(LeadService leadService) : ControllerBase
{
    private long GetCurrentUserId() =>
        long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 0;

    [HttpGet]
    public async Task<IActionResult> GetList(
        [FromQuery] string? keyword, [FromQuery] string? source,
        [FromQuery] string? model, [FromQuery] string? stage,
        [FromQuery] int page = 1, [FromQuery] int size = 20, [FromQuery] string? rules = null)
    {
        var (rows, total) = await leadService.GetListAsync(keyword, source, model, stage, page, size, rules);
        return Ok(new { code = 200, msg = "ok", data = new { rows, total } });
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id)
    {
        var lead = await leadService.GetByIdAsync(id);
        if (lead == null) return Ok(new { code = 404, msg = "线索不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data = lead });
    }

    [HttpPost]
    [RequirePermission(CrmPermissions.LeadManage)]
    public async Task<IActionResult> Create([FromBody] CreateLeadRequest req)
    {
        var lead = await leadService.CreateAsync(
            req.LeadName, req.SourceChannel, req.BusinessModel, req.Stage,
            req.IntentLevel, req.ContactName, req.Phone, req.Remark, GetCurrentUserId());
        return Ok(new { code = 200, msg = "创建成功", data = lead });
    }

    [HttpPut("{id:long}/stage")]
    [RequirePermission(CrmPermissions.LeadManage)]
    public async Task<IActionResult> UpdateStage(long id, [FromBody] UpdateLeadStageRequest req)
    {
        var error = await leadService.UpdateStageAsync(id, req.Stage, req.Remark);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "更新成功", data = (object?)null });
    }

    [HttpPost("{id:long}/convert")]
    [RequirePermission(CrmPermissions.LeadManage)]
    public async Task<IActionResult> Convert(long id, [FromBody] ConvertLeadRequest? req)
    {
        var (customer, error) = await leadService.ConvertAsync(id, GetCurrentUserId(), req?.Level);
        if (error != null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "转化成功", data = customer });
    }
}

public record CreateLeadRequest(
    string LeadName,
    string? SourceChannel,
    string? BusinessModel,
    string? Stage,
    string? IntentLevel,
    string? ContactName,
    string? Phone,
    string? Remark);

public record UpdateLeadStageRequest(string? Stage, string? Remark);

public record ConvertLeadRequest(string? Level);
