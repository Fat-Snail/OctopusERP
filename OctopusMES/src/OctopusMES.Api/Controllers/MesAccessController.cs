using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Controllers;

/// <summary>
/// MES 访问控制查询接口。
///
/// <c>my-perms</c> 是前端按钮门禁的事实源，与 <c>[RequirePermission]</c> 同一套码；
/// 管理员返回通配 <c>*</c>。供应商门户（<c>/api/portal/*</c>）不参与这套码。
/// </summary>
[ApiController]
[Authorize]
[Route("api/mes")]
public class MesAccessController(MesPermissionService perms) : ControllerBase
{
    /// <summary>当前用户权限清单</summary>
    [HttpGet("my-perms")]
    public async Task<IActionResult> MyPerms(CancellationToken ct)
    {
        var list = await perms.GetPermissionListAsync(ct);
        return Ok(new { code = 200, msg = "ok", data = list });
    }

    /// <summary>当前用户的敏感字段可见性（UMC permission claim 同源判定）。</summary>
    [HttpGet("my-field-access")]
    public IActionResult MyFieldAccess() => Ok(new
    {
        code = 200,
        msg = "ok",
        data = new { canViewSensitive = SensitiveFieldPolicy.CanViewSensitive(User) },
    });
}
