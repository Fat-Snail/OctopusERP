using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Controllers;

/// <summary>
/// WMS 访问控制查询接口。
///
/// <c>my-perms</c> 是前端菜单/按钮门禁的唯一事实源，与控制器上的
/// <c>[RequirePermission]</c> 共用同一套码；管理员拿到通配 <c>*</c>。
/// </summary>
[ApiController]
[Authorize]
[Route("api/wms")]
public class WmsAccessController(WmsPermissionService perms) : ControllerBase
{
    /// <summary>当前用户权限清单</summary>
    [HttpGet("my-perms")]
    public async Task<IActionResult> MyPerms(CancellationToken ct)
    {
        var list = await perms.GetPermissionListAsync(ct);
        return Ok(new { code = 200, msg = "ok", data = list });
    }
}
