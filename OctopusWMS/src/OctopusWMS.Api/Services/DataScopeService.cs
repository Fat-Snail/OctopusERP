using Microsoft.EntityFrameworkCore;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Services;

/// <summary>
/// CB-40 数据权限：按 UMC 用户解析货主/国家/仓/店铺范围。
/// 约定：未配置任何 scope 的用户 = 全量可见（向后兼容存量账号）；
/// 一旦配置了 allow scope，则仅可见显式授权的货主；deny scope 优先剔除。
/// </summary>
public class DataScopeService(WmsDbContext db, IHttpContextAccessor accessor)
{
    private long? CurrentUserId
    {
        get
        {
            var sub = accessor.HttpContext?.User.FindFirst("sub")?.Value;
            return long.TryParse(sub, out var id) ? id : null;
        }
    }

    /// <summary>当前用户可见的货主 ID 集合；null 表示不限制（未配置 scope）。空集合表示无权访问任何货主。</summary>
    public async Task<HashSet<long>?> GetAllowedOwnerIdsAsync(long? userId = null)
    {
        userId ??= CurrentUserId;
        if (userId is null) return null;
        var scopes = await db.UserScopes.Where(x => x.UmcUserId == userId).ToListAsync();
        if (scopes.Count == 0) return null; // 未配置 = 全量
        var denied = scopes.Where(x => x.ScopeType == "deny" && x.OwnerId.HasValue)
            .Select(x => x.OwnerId!.Value).ToHashSet();
        var allowed = scopes.Where(x => x.ScopeType == "allow" && x.OwnerId.HasValue)
            .Select(x => x.OwnerId!.Value).ToHashSet();
        if (allowed.Count == 0) return denied; // 只有 deny 时：全量减去 denied
        allowed.ExceptWith(denied);
        return allowed;
    }

    /// <summary>
    /// V2 P3：只读诊断当前用户「实际生效」的数据范围。
    ///
    /// **不拦截、不隐藏数据**：本方法只回答"如果启用拦截，会限制成什么样"，
    /// 供数据权限页与 /health/cross-system 核对配置是否正确。
    /// 未配置任何 scope 的用户返回 unrestricted=true（保持现状：全量可见）。
    /// </summary>
    public async Task<object> GetEffectiveScopeAsync(long? userId = null)
    {
        userId ??= CurrentUserId;
        if (userId is null)
        {
            return new
            {
                restricted = false,
                unrestricted = true,
                reason = "anonymous",
                allow = EmptyDimension(),
                deny = EmptyDimension(),
                note = "匿名/内部调用不受用户范围限制（仅诊断，不拦截）",
            };
        }

        var scopes = await db.UserScopes.AsNoTracking()
            .Where(x => x.UmcUserId == userId)
            .ToListAsync();

        if (scopes.Count == 0)
        {
            return new
            {
                restricted = false,
                unrestricted = true,
                reason = "no-scope-configured",
                userId,
                allow = EmptyDimension(),
                deny = EmptyDimension(),
                note = "未配置范围 = 全量可见（仅诊断，不拦截）",
            };
        }

        return new
        {
            restricted = true,
            unrestricted = false,
            reason = "scope-configured",
            userId,
            allow = Dimension(scopes.Where(x => x.ScopeType == "allow")),
            deny = Dimension(scopes.Where(x => x.ScopeType == "deny")),
            note = "已配置范围；当前仅诊断，不拦截查询（仅诊断，不拦截）",
        };
    }

    private static object Dimension(IEnumerable<WmsUserScope> scopes)
    {
        var rows = scopes.ToList();
        return new
        {
            owners = rows.Where(x => x.OwnerId.HasValue).Select(x => x.OwnerId!.Value).Distinct().ToList(),
            countries = rows.Where(x => !string.IsNullOrWhiteSpace(x.CountryCode))
                .Select(x => x.CountryCode!.ToUpperInvariant()).Distinct().ToList(),
            warehouses = rows.Where(x => x.WarehouseId.HasValue).Select(x => x.WarehouseId!.Value).Distinct().ToList(),
            shops = rows.Where(x => !string.IsNullOrWhiteSpace(x.ShopId)).Select(x => x.ShopId!).Distinct().ToList(),
        };
    }

    private static object EmptyDimension() => new
    {
        owners = Array.Empty<long>(),
        countries = Array.Empty<string>(),
        warehouses = Array.Empty<long>(),
        shops = Array.Empty<string>(),
    };

    public async Task<object> GetScopesAsync(long? userId = null)
    {
        userId ??= CurrentUserId;
        var q = db.UserScopes.AsQueryable();
        if (userId.HasValue) q = q.Where(x => x.UmcUserId == userId);
        var rows = await q.OrderBy(x => x.UmcUserId).ToListAsync();
        return new { rows, total = rows.Count };
    }

    public async Task<(WmsUserScope? Scope, string? Error)> UpsertAsync(WmsUserScope req)
    {
        if (req.UmcUserId <= 0) return (null, "用户 ID 无效");
        if (req.ScopeType != "allow" && req.ScopeType != "deny") return (null, "范围类型必须是 allow/deny");
        if (req.ScopeId > 0)
        {
            var existing = await db.UserScopes.FindAsync(req.ScopeId);
            if (existing is null) return (null, "范围不存在");
            existing.ScopeType = req.ScopeType; existing.OwnerId = req.OwnerId;
            existing.CountryCode = req.CountryCode; existing.WarehouseId = req.WarehouseId;
            existing.ShopId = req.ShopId;
            await db.SaveChangesAsync();
            return (existing, null);
        }
        req.CreatedAt = DateTime.UtcNow;
        db.UserScopes.Add(req);
        await db.SaveChangesAsync();
        return (req, null);
    }

    public async Task<bool> DeleteAsync(long id)
    {
        var scope = await db.UserScopes.FindAsync(id);
        if (scope is null) return false;
        db.UserScopes.Remove(scope);
        await db.SaveChangesAsync();
        return true;
    }
}
