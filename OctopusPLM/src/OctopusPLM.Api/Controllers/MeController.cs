using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusCommon.Services;
using OctopusPLM.Infrastructure.Persistence;

namespace OctopusPLM.Api.Controllers;

/// <summary>当前用户接口</summary>
[ApiController]
public class MeController(PlmDbContext db, UmcUserService umc) : ControllerBase
{
    /// <summary>获取当前用户信息（从 JWT Claims 解析）+ UMC 租户上下文</summary>
    [HttpGet("/api/me")]
    [Authorize]
    public async Task<IActionResult> Me()
    {
        var subject = User.FindFirst("sub")?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrEmpty(subject) || !long.TryParse(subject, out var userId))
            return Unauthorized(new { code = 401, msg = "未登录或 Token 无效" });

        var user = await db.SyncUsers.FirstOrDefaultAsync(u => u.UmcUserId == userId);
        if (user == null)
        {
            var name = User.FindFirst("name")?.Value ?? User.Identity?.Name ?? "unknown";
            var email = User.FindFirst("email")?.Value ?? "";

            user = new Core.Entities.SyncUser
            {
                UmcUserId = userId,
                UserName = name,
                NickName = User.FindFirst("nickname")?.Value ?? name,
                Email = email,
                Status = 1,
                PlmRoles = "plm_user",
                LastSyncAt = DateTime.UtcNow,
            };
            db.SyncUsers.Add(user);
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

        // 保留既有 SyncUser 顶层字段（user.userName / user.umcUserId 等契约不变），增量追加租户字段。
        return Ok(new
        {
            code = 200, msg = "ok",
            data = new
            {
                user.UmcUserId, user.UserName, user.NickName, user.Email, user.PhoneNumber, user.Status,
                localPlmRoles = user.PlmRoles, user.LastSyncAt,
                userId, tenantId, tenant,
                dept = snapshot?.DeptName, scopeLabel,
                plmRoles = roles.ToArray()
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
