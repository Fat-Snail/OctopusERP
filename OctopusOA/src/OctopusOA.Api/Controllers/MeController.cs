using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusOA.Api.Persistence;
using OctopusCommon.Seeding;
using OctopusCommon.Services;
using System.Security.Claims;

namespace OctopusOA.Api.Controllers;

/// <summary>当前用户接口</summary>
[ApiController]
public class MeController : ControllerBase
{
    private readonly OaDbContext _db;
    private readonly UmcUserService _umc;
    public MeController(OaDbContext db, UmcUserService umc) { _db = db; _umc = umc; }

    /// <summary>获取当前用户信息（从 JWT Claims 或回退到 Header）</summary>
    [HttpGet("/api/me")]
    [Authorize]
    public async Task<IActionResult> Me()
    {
        var subject = User.FindFirst("sub")?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrEmpty(subject) || !long.TryParse(subject, out var userId))
            return Unauthorized(new { code = 401, msg = "未登录或 Token 无效" });

        var user = _db.SyncUsers.FirstOrDefault(u => u.UmcUserId == userId);
        if (user == null)
        {
            var name = User.FindFirst("name")?.Value ?? User.Identity?.Name ?? "unknown";
            var email = User.FindFirst("email")?.Value ?? "";
            var roles = User.FindAll("role").Select(c => c.Value).ToList();

            user = new SyncUser
            {
                UmcUserId = userId,
                UserName = name,
                NickName = User.FindFirst("nickname")?.Value ?? name,
                Email = email,
                Status = 1,
                LastSyncAt = DateTime.UtcNow,
                OaRoles = roles,
            };
            _db.SyncUsers.Add(user);
            _db.SaveChanges();
        }

        var snapshot = await _umc.GetAsync(userId);
        var (tenantId, tenant) = ResolveCompany(snapshot?.DeptId);
        var roleList = User.FindAll("role").Select(c => c.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scopeLabel = roleList.Contains("admin") ? "全局管理员"
            : roleList.Contains(DemoCompanyProfile.YiYouAdminRoleKey) ? "本集团租户管理员"
            : "本人及公海数据";

        return Ok(new { code = 200, msg = "ok", data = new {
            user.UmcUserId, user.UserName, user.NickName, user.Email, user.Avatar, user.Status,
            tenantId, tenant, dept = snapshot?.DeptName, scopeLabel, oaRoles = roleList.ToArray(),
        } });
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
