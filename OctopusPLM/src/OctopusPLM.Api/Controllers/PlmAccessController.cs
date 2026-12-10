using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusPLM.Api.Services;

namespace OctopusPLM.Api.Controllers;

/// <summary>
/// PLM 访问控制查询接口：<c>my-perms</c> 与命名策略同源。
///
/// PLM 的写端点用 <c>[Authorize(Policy = "ProductManage")]</c> 这类命名策略把关，
/// 前端此前只能凭「角色名是不是 admin/editor」猜按钮该不该显示。本接口把
/// 同一张规则表（<see cref="PlmPolicies.Rules"/>）算出的权限码交给前端，
/// 管理员返回通配 <c>*</c>。
/// </summary>
[ApiController]
[Authorize]
[Route("api/plm")]
public class PlmAccessController(PlmPermissionService perms) : ControllerBase
{
    /// <summary>当前用户权限清单</summary>
    [HttpGet("my-perms")]
    public async Task<IActionResult> MyPerms(CancellationToken ct)
    {
        var list = await perms.GetPermissionListAsync(ct);
        return Ok(new { code = 200, msg = "ok", data = list });
    }
}
