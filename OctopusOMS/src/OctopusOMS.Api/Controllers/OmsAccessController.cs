using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusOMS.Api.Services;

namespace OctopusOMS.Api.Controllers;

/// <summary>
/// OMS 访问控制查询接口：<c>my-perms</c> 与控制器上的
/// <c>[RequirePermission]</c> 共用同一套码，是前端按钮门禁的事实源。
/// 渠道回调 webhook 与 <c>/api/plm/products</c> 批量读不参与用户权限。
/// </summary>
[ApiController]
[Authorize]
[Route("api/oms")]
public class OmsAccessController(OmsPermissionService perms) : ControllerBase
{
    /// <summary>当前用户权限清单（管理员返回通配 <c>*</c>）</summary>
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
