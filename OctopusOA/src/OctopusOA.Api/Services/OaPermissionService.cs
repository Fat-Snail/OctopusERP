using Microsoft.EntityFrameworkCore;
using OctopusOA.Api.Persistence;
using System.Security.Claims;

namespace OctopusOA.Api.Services;

/// <summary>
/// 当前请求的 OA 权限解析：JWT 平台角色 + OA 本地角色 → 权限集合。
/// Scoped，每请求解析一次（同请求内多次判定不重复查库）。
/// </summary>
public class OaPermissionService(
    IHttpContextAccessor http,
    OaDbContext db,
    ILogger<OaPermissionService> logger)
{
    private HashSet<string>? _cached;

    /// <summary>当前用户权限集合；未登录返回空集（调用方按拒绝处理）。</summary>
    public async Task<HashSet<string>> GetPermissionsAsync(CancellationToken ct = default)
    {
        if (_cached is not null) return _cached;

        var user = http.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return _cached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 平台角色：OpenIddict 的 role claim 在 MapInboundClaims=false 下保持原名
        var platformRoles = user.FindAll("role").Select(c => c.Value)
            .Concat(user.FindAll(ClaimTypes.Role).Select(c => c.Value))
            .ToList();

        // OA 本地角色存在 oa_sync_user.OaRoles（JSON 列，无法在 SQL 里 SelectMany，故取行后内存读）
        var userId = ParseUserId(user);
        List<string> oaRoles = [];
        if (userId is not null)
        {
            // SyncUser 可能还没建（用户从未打开过 OA）→ 只按平台角色判定
            var row = await db.SyncUsers.FirstOrDefaultAsync(u => u.UmcUserId == userId, ct);
            if (row?.OaRoles is not null) oaRoles = row.OaRoles;
        }

        _cached = OaPermissions.Resolve(platformRoles, oaRoles);
        logger.LogDebug("OA 权限解析 userId={UserId} platform=[{P}] oa=[{O}] → {Count} 项",
            userId, string.Join(",", platformRoles), string.Join(",", oaRoles), _cached.Count);
        return _cached;
    }

    /// <summary>是否具备某项权限（含通配）。</summary>
    public async Task<bool> AllowsAsync(string permission, CancellationToken ct = default) =>
        OaPermissions.Allows(await GetPermissionsAsync(ct), permission);

    /// <summary>
    /// 当前用户权限清单，供前端菜单门禁（<c>GET /api/oa/my-perms</c>）。
    /// 管理员会返回通配 <c>*</c>，前端据此放行全部管理入口。
    /// </summary>
    public async Task<List<string>> GetPermissionListAsync(CancellationToken ct = default)
    {
        var perms = await GetPermissionsAsync(ct);
        return perms.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static long? ParseUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirst("sub")?.Value
                  ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return long.TryParse(raw, out var id) ? id : null;
    }
}
