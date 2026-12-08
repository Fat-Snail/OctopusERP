using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Controllers;

/// <summary>
/// CRM 访问控制查询接口。
///
/// <c>my-perms</c> 与控制器上的 <c>[RequirePermission]</c> 共用同一套码，
/// 是前端按钮显隐的唯一事实源；管理员返回通配 <c>*</c>。
/// 门户端点（<c>/api/portal/*</c>）不参与这套权限码——它们面向
/// customer/supplier 令牌，靠 sub 做行级隔离。
/// </summary>
[ApiController]
[Authorize]
[Route("api/crm")]
public class CrmAccessController(CrmPermissionService perms) : ControllerBase
{
    /// <summary>当前用户权限清单</summary>
    [HttpGet("my-perms")]
    public async Task<IActionResult> MyPerms(CancellationToken ct)
    {
        var list = await perms.GetPermissionListAsync(ct);
        return Ok(new { code = 200, msg = "ok", data = list });
    }
}
