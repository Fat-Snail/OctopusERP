using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OctopusCommon.Services;
using System.Security.Claims;

namespace OctopusMES.Api.Controllers;

/// <summary>
/// MES 侧边栏菜单事实源（MENU_UPGRADE_PLAN P2）。
/// 优先取 UMC 下发；UMC 不可达时回退本地清单，不把用户锁在系统外。
/// </summary>
[ApiController]
[Authorize]
[Route("api/mes")]
public class MesMyMenusController(
    UmcMenuService menus,
    UmcMenuCache menuCache) : ControllerBase
{
    private const string SystemCode = "mes";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

    [HttpGet("my-menus")]
    public async Task<IActionResult> MyMenus(CancellationToken ct)
    {
        var raw = User.FindFirst("sub")?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(raw, out var userId))
            return Ok(new { code = 200, msg = "ok", data = new { source = "anonymous", menus = Array.Empty<object>() } });

        var cached = menuCache.Get(SystemCode, userId);
        if (cached is not null)
            return Ok(new { code = 200, msg = "ok", data = new { source = "umc", menus = cached } });

        var fromUmc = await menus.GetMyMenusAsync(SystemCode, userId, ct);
        if (fromUmc is not null)
        {
            // 空菜单同样来自 UMC 的角色授权结果，不能被前端误当作“服务不可达”而回退本地全量菜单。
            if (fromUmc.Count > 0) menuCache.Set(SystemCode, userId, fromUmc, CacheTtl);
            return Ok(new { code = 200, msg = "ok", data = new { source = "umc", menus = fromUmc } });
        }

        // UMC 不可达：返回空清单，前端保留本地 groups，不锁死用户
        return Ok(new { code = 200, msg = "ok", data = new { source = "local", menus = Array.Empty<object>() } });
    }
}
