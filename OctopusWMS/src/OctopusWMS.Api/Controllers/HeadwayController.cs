using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/headway")]
public class HeadwayController(HeadwayService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] string? transportMode, [FromQuery] string? keyword)
    {
        var data = await svc.GetListAsync(status, transportMode, keyword);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("transitions")]
    public IActionResult Transitions() => Ok(new
    {
        code = 200, msg = "ok",
        data = HeadwayService.AllowedTransitions.ToDictionary(x => x.Key, x => x.Value),
    });

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(long id)
    {
        var data = await svc.GetByIdAsync(id);
        if (data is null) return Ok(new { code = 404, msg = "运输单不存在", data = (object?)null });
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpPost]
    [RequirePermission(WmsPermissions.OutboundManage)]
    public async Task<IActionResult> Create([FromBody] WmsHeadwayShipment req)
    {
        var data = await svc.CreateAsync(req);
        return Ok(new { code = 200, msg = "创建成功", data });
    }

    [HttpPut("{id}")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    public async Task<IActionResult> Update(long id, [FromBody] WmsHeadwayShipment req)
    {
        var (data, error) = await svc.UpdateAsync(id, req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "保存成功", data });
    }

    /// <summary>状态机流转：planned→departed→in_transit→arrived→customs→closed，另可在前期取消。</summary>
    [HttpPut("{id}/status")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    public async Task<IActionResult> Transition(long id, [FromBody] StatusRequest req)
    {
        var (data, error) = await svc.TransitionAsync(id, req.Status);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "状态已更新", data });
    }

    [HttpDelete("{id}")]
    [RequirePermission(WmsPermissions.OutboundManage)]
    public async Task<IActionResult> Delete(long id)
    {
        var error = await svc.DeleteAsync(id);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "删除成功", data = (object?)null });
    }
}

public record StatusRequest(string Status);
