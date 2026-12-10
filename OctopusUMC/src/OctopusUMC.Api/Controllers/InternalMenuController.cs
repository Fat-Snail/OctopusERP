using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusUMC.Api.DTOs;
using OctopusUMC.Api.Services;
using OctopusUMC.Infrastructure.Persistence;
using OctopusCommon.Security;

namespace OctopusUMC.Api.Controllers;

/// <summary>
/// 业务系统菜单下发接口（MENU_UPGRADE_PLAN P1），供各子系统后端调用，不对浏览器开放。
///
/// 鉴权与用户/策略内部端点一致：<c>X-Internal-Secret</c>（InternalApi:SharedSecret），
/// 未配置时 fail-closed。调用方必须传真实终端用户 ID，不得传服务账号。
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/internal/menus")]
public class InternalMenuController(
    ApplicationDbContext db,
    MenuScopeService scope,
    IConfiguration config,
    IHostEnvironment env) : ControllerBase
{
    private string? SharedSecret => InternalApiSecret.Resolve(config, env);
    private const string NotConfigured = "内部接口密钥未配置";

    /// <summary>查询指定用户在指定系统可见的菜单（M + C，扁平，不含 F 按钮）。</summary>
    [HttpPost("my-menus")]
    public async Task<ApiResponse<List<InternalMenuDto>>> GetMyMenus(
        [FromBody] InternalMenuRequest req, CancellationToken ct)
    {
        if (SharedSecret is null)
            return ApiResponse<List<InternalMenuDto>>.Fail(NotConfigured, 401);
        if (!Authorized())
            return ApiResponse<List<InternalMenuDto>>.Fail("无权访问", 401);
        if (req is null || req.UserId <= 0 || string.IsNullOrWhiteSpace(req.SystemCode))
            return ApiResponse<List<InternalMenuDto>>.Fail("参数无效", 400);

        var system = MenuScopeService.Normalize(req.SystemCode);
        if (system != req.SystemCode.Trim().ToLowerInvariant())
            return ApiResponse<List<InternalMenuDto>>.Fail("系统代码无效", 400);

        var isAdmin = await IsAdminAsync(req.UserId, ct);
        var menus = await scope.ResolveAsync(system, req.UserId, isAdmin, ct);

        return ApiResponse<List<InternalMenuDto>>.Success(menus.Select(m => new InternalMenuDto
        {
            MenuId = m.MenuId,
            ParentId = m.ParentId,
            SystemCode = m.SystemCode,
            MenuName = m.MenuName,
            MenuType = m.MenuType,
            Path = m.Path,
            Component = m.Component,
            Permission = m.Permission,
            Icon = m.Icon,
            OrderNum = m.OrderNum,
            Visible = m.Visible,
        }).ToList(), "ok");
    }

    private bool Authorized()
    {
        var provided = Request.Headers["X-Internal-Secret"].ToString();
        return !string.IsNullOrWhiteSpace(provided)
               && string.Equals(provided, SharedSecret, StringComparison.Ordinal);
    }

    private async Task<bool> IsAdminAsync(long userId, CancellationToken ct) =>
        await (from ur in db.UserRoles.AsNoTracking()
               join r in db.Roles.AsNoTracking() on ur.RoleId equals r.RoleId
               where ur.UserId == userId && r.RoleKey == "admin"
               select r.RoleId).AnyAsync(ct);
}
