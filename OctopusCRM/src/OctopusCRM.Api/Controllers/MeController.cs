using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusCommon.Services;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Controllers;

[ApiController]
[Route("api/me")]
[AllowAnonymous]
public class MeController(CrmDbContext db, UmcUserService umc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetMe()
    {
        if (!User.Identity?.IsAuthenticated ?? true)
            return Ok(new { code = 401, msg = "未登录", data = (object?)null });

        var sub = User.FindFirst("sub")?.Value;
        var userId = long.TryParse(sub, out var uid) ? uid : 0;

        var syncUser = await db.SyncUsers.FirstOrDefaultAsync(x => x.UmcUserId == userId);

        var crmRoles = new List<string>();
        if (syncUser != null)
        {
            // 根据业务逻辑动态赋予 CRM 角色
            // 实际项目可从数据库读取 CRM 角色表
            crmRoles.Add("crm_user");
        }

        // 租户/公司来自 UMC 唯一用户主数据（ADR-010）：部门快照向上找到部门树根节点。
        // UMC 不可达或用户未分配部门时留空，前端显示「未知租户」，绝不伪造。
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
                userName = User.FindFirst("preferred_username")?.Value
                           ?? syncUser?.UserName ?? string.Empty,
                nickName = User.FindFirst("nickname")?.Value ?? syncUser?.NickName,
                email = User.FindFirst("email")?.Value ?? syncUser?.Email,
                tenantId,
                tenant,
                dept = snapshot?.DeptName,
                scopeLabel,
                crmRoles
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
