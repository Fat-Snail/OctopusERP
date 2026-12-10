using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Security;
using OctopusHRM.Api.Services;

namespace OctopusHRM.Api.Controllers;

/// <summary>
/// HRM 访问控制查询接口：<c>my-perms</c> 与 <c>[RequirePermission]</c> 同源。
///
/// HRM 的写端点当前只对 admin 开放（薪资与员工档案敏感），因此普通员工的
/// 清单会是空数组——前端据此隐藏入口，而不是靠「角色名是不是 admin」去猜。
/// </summary>
[ApiController]
[Authorize]
[Route("api/hrm")]
public class HrmAccessController(HrmPermissionService perms) : ControllerBase
{
    /// <summary>当前用户权限清单（管理员返回通配 <c>*</c>）</summary>
    [HttpGet("my-perms")]
    public async Task<IActionResult> MyPerms(CancellationToken ct)
    {
        var list = await perms.GetPermissionListAsync(ct);
        return Ok(new { code = 200, msg = "ok", data = list });
    }

    /// <summary>
    /// 当前用户的敏感字段可见性。UMC 签发 JWT 时写入 permission claim，
    /// 这里与 UMC 的字段权限服务同源判定；前端据此遮蔽薪资等字段。
    /// </summary>
    [HttpGet("my-field-access")]
    public IActionResult MyFieldAccess() => Ok(new
    {
        code = 200,
        msg = "ok",
        data = new { canViewSensitive = SensitiveFieldPolicy.CanViewSensitive(User) },
    });
}
