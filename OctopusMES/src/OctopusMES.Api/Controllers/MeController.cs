using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusCommon.Services;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/me")]
public class MeController(MesDbContext db, UmcUserService umc) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Me()
    {
        var sub = User.FindFirst("sub")?.Value;
        if (!long.TryParse(sub, out var userId))
            return Ok(new { code = 401, msg = "未认证", data = (object?)null });

        var syncUser = await db.SyncUsers.FirstOrDefaultAsync(u => u.UmcUserId == userId);
        if (syncUser is null)
        {
            syncUser = new MesSyncUser
            {
                UmcUserId = userId,
                UserName = User.FindFirst("name")?.Value ?? sub!,
                Email = User.FindFirst("email")?.Value,
                Status = 1,
                LastSyncAt = DateTime.UtcNow,
            };
            db.SyncUsers.Add(syncUser);
            await db.SaveChangesAsync();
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
            code = 200, msg = "ok",
            data = new
            {
                syncUser.UmcUserId, syncUser.UserName, syncUser.NickName, syncUser.Email, syncUser.Avatar, syncUser.Status,
                userId, tenantId, tenant,
                dept = snapshot?.DeptName, scopeLabel,
                mesRoles = roles.ToArray()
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
