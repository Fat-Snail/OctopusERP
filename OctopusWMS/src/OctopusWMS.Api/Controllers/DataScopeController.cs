using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>CB-40 权限与数据隔离：用户维度货主/国家/仓/店铺范围管理。</summary>
[Authorize]
[ApiController]
[Route("api/permissions/scopes")]
public class DataScopeController(DataScopeService svc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? userId)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetScopesAsync(userId) });

    /// <summary>V2 P3：当前用户实际生效范围（只读诊断，不改变查询行为）。</summary>
    [HttpGet("effective")]
    public async Task<IActionResult> Effective([FromQuery] long? userId)
        => Ok(new { code = 200, msg = "ok", data = await svc.GetEffectiveScopeAsync(userId) });

    [HttpPost]
    [RequirePermission(WmsPermissions.ScopeManage)]
    public async Task<IActionResult> Upsert([FromBody] WmsUserScope req)
    {
        var (data, error) = await svc.UpsertAsync(req);
        if (error is not null) return Ok(new { code = 400, msg = error, data = (object?)null });
        return Ok(new { code = 200, msg = "范围已保存", data });
    }

    [HttpDelete("{id:long}")]
    [RequirePermission(WmsPermissions.ScopeManage)]
    public async Task<IActionResult> Delete(long id)
    {
        var ok = await svc.DeleteAsync(id);
        return ok
            ? Ok(new { code = 200, msg = "范围已删除", data = (object?)true })
            : Ok(new { code = 404, msg = "范围不存在", data = (object?)false });
    }
}
