using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Controllers;

/// <summary>
/// YE-34 角色工作台：采购工作台（李梅）/ MC 物控工作台（黄建伟）。
/// 管理员（admin / yiyi_admin）看全量；采购员只看自己负责的询价；物控看全公司计划与缺口。
/// </summary>
[Authorize]
[ApiController]
public class WorkbenchController(WorkbenchService svc) : ControllerBase
{
    private long UserId => long.TryParse(User.FindFirst("sub")?.Value, out var id) ? id : 1;

    [HttpGet("api/buyer-workbench")]
    [RequirePermission(MesPermissions.BuyerWorkbenchView)]
    public async Task<IActionResult> Buyer(CancellationToken ct)
    {
        var scopeAll = User.IsInRole("admin") || User.IsInRole("yiyi_admin");
        var data = await svc.BuyerAsync(UserId, scopeAll, ct);
        return Ok(new { code = 200, msg = "ok", data });
    }

    [HttpGet("api/mc-workbench")]
    [RequirePermission(MesPermissions.McWorkbenchView)]
    public async Task<IActionResult> Mc(CancellationToken ct)
    {
        var data = await svc.McAsync(ct);
        return Ok(new { code = 200, msg = "ok", data });
    }
}
