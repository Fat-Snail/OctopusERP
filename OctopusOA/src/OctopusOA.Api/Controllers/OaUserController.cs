using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusOA.Api.Filters;
using OctopusOA.Api.Persistence;
using OctopusOA.Api.Services;

namespace OctopusOA.Api.Controllers;

/// <summary>OA 用户管理接口</summary>
[ApiController]
[Route("api/oa")]
[Authorize]
public class OaUserController(OaDbContext db, OaPermissionService perms) : ControllerBase
{
    private readonly OaDbContext _db = db;

    /// <summary>OA 角色定义</summary>
    public static readonly Dictionary<string, string> RoleDefinitions = new()
    {
        ["oa_admin"] = "OA 管理员",
        ["oa_user"] = "普通员工",
        ["oa_manager"] = "部门主管",
    };

    /// <summary>已同步用户列表</summary>
    [HttpGet("user/list")]
    [HasOaPermission(OaPermissions.OaRoleAssign)]
    public IActionResult GetUserList()
    {
        var list = _db.SyncUsers.ToList().Select(u => new
        {
            u.Id, u.UmcUserId, u.UserName, u.NickName, u.Email,
            u.PhoneNumber, u.Avatar, u.Status, u.OaRoles, u.LastSyncAt
        }).ToList();
        return Ok(new { code = 200, msg = "ok", data = new { rows = list, total = list.Count } });
    }

    /// <summary>修改用户 OA 角色</summary>
    [HttpPut("user/{id:long}/roles")]
    [HasOaPermission(OaPermissions.OaRoleAssign)]
    public IActionResult UpdateRoles(long id, [FromBody] UpdateOaRolesRequest req)
    {
        var user = _db.SyncUsers.FirstOrDefault(u => u.Id == id);
        if (user == null) return Ok(new { code = 404, msg = "用户不存在" });

        user.OaRoles = req.OaRoles.Where(r => RoleDefinitions.ContainsKey(r)).ToList();
        _db.SaveChanges();
        return Ok(new { code = 200, msg = "角色更新成功" });
    }

    /// <summary>OA 角色列表（定义只读，供分配界面下拉）</summary>
    [HttpGet("role/list")]
    [HasOaPermission(OaPermissions.OaRoleAssign)]
    public IActionResult GetRoleList()
    {
        var list = RoleDefinitions.Select(kv => new { roleKey = kv.Key, roleName = kv.Value }).ToList();
        return Ok(new { code = 200, msg = "ok", data = list });
    }

    /// <summary>
    /// 当前用户权限清单。前端菜单/按钮门禁以此为准，与后端判定同一事实源，
    /// 避免「前端用 isAdmin 猜、后端用另一套规则拦」两边不一致。
    /// 管理员会拿到通配 `*`。
    /// </summary>
    [HttpGet("my-perms")]
    public async Task<IActionResult> MyPerms(CancellationToken ct)
    {
        var list = await perms.GetPermissionListAsync(ct);
        return Ok(new { code = 200, msg = "ok", data = list });
    }
}

public class UpdateOaRolesRequest
{
    public List<string> OaRoles { get; set; } = new();
}
