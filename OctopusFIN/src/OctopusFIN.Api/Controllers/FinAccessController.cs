using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusFIN.Api.Services;

namespace OctopusFIN.Api.Controllers;

/// <summary>
/// FIN 访问控制查询接口。
///
/// <c>my-perms</c> 是前端菜单/按钮门禁的唯一事实源：后端用同一套
/// <see cref="FinPermissionService"/> 判定，避免「前端用 isAdmin 猜、后端另一套规则拦」。
/// 响应形状与 OA 的 <c>/api/oa/my-perms</c> 一致，前端 unwrap 逻辑可复用。
/// </summary>
[ApiController]
[Authorize]
[Route("api/fin")]
public class FinAccessController(FinPermissionService perms) : ControllerBase
{
    /// <summary>当前用户权限清单（管理员返回通配 <c>*</c>）</summary>
    [HttpGet("my-perms")]
    public async Task<IActionResult> MyPerms(CancellationToken ct)
    {
        var list = await perms.GetPermissionListAsync(ct);
        return Ok(new { code = 200, msg = "ok", data = list });
    }
}
