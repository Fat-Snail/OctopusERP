using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Seeding;
using OctopusCommon.Services;

namespace OctopusOMS.Api.Controllers;

/// <summary>当前登录用户的 UMC 身份上下文（租户/部门/数据范围），只读，不伪造。</summary>
[ApiController]
[Route("api/me")]
[AllowAnonymous]
public class MeController(UmcUserService umc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetMe()
    {
        if (!User.Identity?.IsAuthenticated ?? true)
            return Ok(new { code = 401, msg = "未登录", data = (object?)null });

        var sub = User.FindFirst("sub")?.Value;
        var userId = long.TryParse(sub, out var uid) ? uid : 0;
        var snapshot = await umc.GetAsync(userId);
        var (tenantId, tenant) = ResolveCompany(snapshot?.DeptId);

        var roles = User.FindAll("role").Select(c => c.Value)
            .Concat(User.FindAll(ClaimTypes.Role).Select(c => c.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scopeLabel = roles.Contains("admin") ? "全局管理员"
            : roles.Contains(DemoCompanyProfile.YiYouAdminRoleKey) ? "本集团租户管理员"
            : "本人及公海数据";

        return Ok(new
        {
            code = 200,
            msg = "ok",
            data = new
            {
                userId,
                userName = User.FindFirst("preferred_username")?.Value ?? string.Empty,
                nickName = User.FindFirst("nickname")?.Value,
                email = User.FindFirst("email")?.Value,
                tenantId,
                tenant,
                dept = snapshot?.DeptName,
                scopeLabel,
                omsRoles = roles.ToArray()
            }
        });
    }

    private static (long? CompanyId, string CompanyName) ResolveCompany(long? deptId)
    {
        if (deptId is not { } id) return (null, string.Empty);
        var byId = DemoCompanyProfile.Departments.ToDictionary(d => d.Id);
        (long Id, long ParentId, string Name, int Order)? cur = byId.GetValueOrDefault(id);
        while (cur is not null)
        {
            if (cur.Value.ParentId == 0) return (cur.Value.Id, cur.Value.Name);
            cur = byId.GetValueOrDefault(cur.Value.ParentId);
        }
        return (null, string.Empty);
    }
}
