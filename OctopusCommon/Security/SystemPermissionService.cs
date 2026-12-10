using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace OctopusCommon.Security;

/// <summary>
/// 子系统本地 RBAC 的共享底座。
///
/// 背景：UMC 负责「身份 + 平台角色」，但各业务系统（FIN/WMS/CRM/…）的功能权限
/// 不适合塞进 UMC 的 <c>sys_menu</c>——那会让那张表变成跨系统大杂烩，且各系统
/// 发布节奏不同。此约定与 OA 既有实现（<c>OaPermissions</c>）保持一致：
/// **权限码由各系统自己声明，UMC 只管身份与角色**。
///
/// 判定链路（fail-closed）：
/// 1. 未认证 → 空集（调用方按拒绝处理）；
/// 2. 平台角色含 <c>admin</c> → 通配 <see cref="Wildcard"/>，即「admin 全量」；
/// 3. 其余平台角色按 <see cref="PlatformRolePermissions"/> 取并集；
/// 4. 本地角色（<see cref="LocalRolePermissions"/> + <see cref="GetLocalRolesAsync"/>）取并集；
/// 5. 一个可识别角色都没有 → <see cref="FallbackPermissions"/>。
///
/// 第 5 步刻意不是「空集」的场景由子类决定：OA 需要全员能发起审批，所以给了
/// 日常三件套；FIN 这类非全员系统则应当返回空集（普通员工本来就不该进财务）。
/// </summary>
public abstract class SystemPermissionService(IHttpContextAccessor http)
{
    /// <summary>超级权限通配</summary>
    public const string Wildcard = "*";

    /// <summary>平台角色（UMC JWT 的 role claim）→ 权限集合</summary>
    protected abstract IReadOnlyDictionary<string, string[]> PlatformRolePermissions { get; }

    /// <summary>本系统自定义角色 → 权限集合；无本地角色体系时留空</summary>
    protected virtual IReadOnlyDictionary<string, string[]> LocalRolePermissions
        => EmptyRoleMap;

    /// <summary>无任何可识别角色时的兜底权限</summary>
    protected virtual string[] FallbackPermissions => [];

    /// <summary>
    /// 本地角色来源（例如从本系统的用户镜像表读）。默认无本地角色。
    /// </summary>
    protected virtual Task<IReadOnlyList<string>> GetLocalRolesAsync(
        long? userId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<string>>([]);

    private static readonly IReadOnlyDictionary<string, string[]> EmptyRoleMap =
        new Dictionary<string, string[]>();

    private HashSet<string>? _cached;

    /// <summary>
    /// 权限来源开关：<c>local</c>（默认，完全沿用本地映射）/ <c>umc</c>（只用 JWT 的
    /// permission claim）/ <c>union</c>（并集，灰度期推荐）。配置键 Octopus:PermissionSource。
    /// 读不到配置（如单元测试直接 new）时按 local，保证既有行为零变化。
    /// </summary>
    public const string PermissionSourceConfigKey = "Octopus:PermissionSource";

    private string ReadPermissionSource()
    {
        var config = http.HttpContext?.RequestServices?.GetService(typeof(IConfiguration)) as IConfiguration;
        var raw = config?[PermissionSourceConfigKey];
        return string.IsNullOrWhiteSpace(raw) ? "local" : raw.Trim().ToLowerInvariant();
    }

    /// <summary>当前请求的权限集合（每请求解析一次）。</summary>
    public async Task<HashSet<string>> GetPermissionsAsync(CancellationToken ct = default)
    {
        if (_cached is not null) return _cached;

        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true)
            return _cached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var platformRoles = ReadRoles(principal);
        var userId = ReadUserId(principal);
        var localRoles = await GetLocalRolesAsync(userId, ct);

        var local = Resolve(platformRoles, localRoles);
        var source = ReadPermissionSource();

        // local：历史行为，一行不动
        if (source == "local") return _cached = local;

        // admin 恒为通配，不受来源切换影响（避免灰度期管理员失权）
        if (platformRoles.Contains("admin", StringComparer.OrdinalIgnoreCase))
            return _cached = new HashSet<string>([Wildcard], StringComparer.OrdinalIgnoreCase);

        var claimPerms = principal.FindAll("permission").Select(c => c.Value)
            .Where(v => !string.IsNullOrWhiteSpace(v)).ToArray();
        var hasGlobalWildcard = claimPerms.Contains("*:*:*");

        // umc：只用 UMC 下发的权限码；union：本地映射 ∪ UMC
        if (source == "umc")
        {
            var umc = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (hasGlobalWildcard) umc.Add(Wildcard);
            foreach (var p in claimPerms) umc.Add(p);
            return _cached = umc;
        }

        if (source == "union")
        {
            if (hasGlobalWildcard) local.Add(Wildcard);
            foreach (var p in claimPerms) local.Add(p);
            return _cached = local;
        }

        // 未知值一律按 local（fail-safe，拼错配置不会锁死系统）
        return _cached = local;
    }

    /// <summary>是否具备某项权限（含通配）。</summary>
    public async Task<bool> AllowsAsync(string permission, CancellationToken ct = default) =>
        Allows(await GetPermissionsAsync(ct), permission);

    /// <summary>
    /// 权限清单，供前端菜单/按钮门禁（各系统 <c>GET /api/{sys}/my-perms</c>）。
    /// 前端与后端判定共用同一事实源，避免「前端猜、后端拦」两套规则。
    /// </summary>
    public async Task<List<string>> GetPermissionListAsync(CancellationToken ct = default) =>
        (await GetPermissionsAsync(ct))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>纯函数版解析，便于单元测试直接覆盖。</summary>
    public HashSet<string> Resolve(
        IEnumerable<string?>? platformRoles,
        IEnumerable<string?>? localRoles)
    {
        var perms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // admin 全量：与 UMC 的 *:*:* 语义对齐，避免每个系统再维护一份「管理员能干什么」
        if (platformRoles?.Contains("admin", StringComparer.OrdinalIgnoreCase) == true)
        {
            perms.Add(Wildcard);
            return perms;
        }

        var recognized = false;
        foreach (var role in platformRoles ?? [])
        {
            if (string.IsNullOrWhiteSpace(role)) continue;
            if (!PlatformRolePermissions.TryGetValue(role, out var mapped)) continue;
            recognized = true;
            foreach (var p in mapped) perms.Add(p);
        }

        foreach (var role in localRoles ?? [])
        {
            if (string.IsNullOrWhiteSpace(role)) continue;
            if (!LocalRolePermissions.TryGetValue(role, out var mapped)) continue;
            recognized = true;
            foreach (var p in mapped) perms.Add(p);
        }

        if (!recognized)
            foreach (var p in FallbackPermissions) perms.Add(p);

        return perms;
    }

    /// <summary>权限判定（含通配）。</summary>
    public static bool Allows(HashSet<string> perms, string permission) =>
        perms.Contains(Wildcard) || perms.Contains(permission);

    private static IEnumerable<string> ReadRoles(ClaimsPrincipal user)
        // OpenIddict/JwtBearer 在 MapInboundClaims=false 下保持原名 "role"；
        // 两类都读，兼容 Cookie 与 JWT 两种载体。
        => user.FindAll("role").Select(c => c.Value)
               .Concat(user.FindAll(ClaimTypes.Role).Select(c => c.Value));

    protected static long? ReadUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return long.TryParse(raw, out var id) ? id : null;
    }
}
