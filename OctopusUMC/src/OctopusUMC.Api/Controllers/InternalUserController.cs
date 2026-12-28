using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OctopusUMC.Api.DTOs;
using OctopusUMC.Api.Services;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;
using OctopusCommon.Security;
using System.Security.Claims;

namespace OctopusUMC.Api.Controllers;

/// <summary>
/// 内部用户登记接口（供其它子系统调用，不对浏览器开放）。
///
/// ADR-010 的核心：**UMC 是唯一用户主数据源**。
/// 零售域邀请注册不再直接调 Keycloak 建号，而是调这里建号，
/// 再由 UMC 同步到 Keycloak —— 这样在 5173 的用户管理里能看到、能停用、能改密。
///
/// 鉴权：共享密钥头 <c>X-Internal-Secret</c>（配置 InternalApi:SharedSecret）。
/// 这些用户标记为 <c>user_type=partner</c>（邀约店面会员）或 customer + <c>source=retail</c>，
/// 内部接口绝不允许建 employee，因此不会被 UserSyncService 下发到 OA 通讯录等下游。
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/internal/users")]
public class InternalUserController(
    ApplicationDbContext db,
    KeycloakSyncService keycloak,
    IConfiguration config,
    IHostEnvironment env,
    ILogger<InternalUserController> logger,
    DataScopeService dataScope,
    SensitiveFieldService sensitive) : ControllerBase
{
    /// <summary>
    /// 解析内部密钥。**fail-closed**：非 Development/Test 且未配置时返回 null，
    /// 此时一律拒绝请求，绝不回退到仓库里公开的开发密钥。
    /// </summary>
    private string? SharedSecret => InternalApiSecret.Resolve(config, env);

    private bool Authorized() =>
        InternalApiSecret.Matches(Request.Headers["X-Internal-Secret"].FirstOrDefault(), SharedSecret);

    private const string NotConfigured = "服务端未配置内部接口密钥（InternalApi:SharedSecret），已拒绝请求";

    /// <summary>
    /// 按 ID 批量查询用户展示信息（供 WMS/MES/OMS 等把操作人 ID 渲染成「姓名（部门）」）。
    ///
    /// 鉴权沿用 X-Internal-Secret（fail-closed），但本端点返回 401 而不是 403：
    /// 它是**读**接口，语义上「未认证」比「无权限」准确，且与 PLM 内部批量的 401 对齐。
    /// 只返回展示字段；查不到的 ID 静默跳过，停用用户照常返回。
    /// </summary>
    [HttpPost("batch")]
    public async Task<ApiResponse<List<InternalUserDto>>> Batch(
        [FromBody] InternalUserBatchRequest req, CancellationToken ct)
    {
        if (SharedSecret is null)
            return ApiResponse<List<InternalUserDto>>.Fail(NotConfigured, 401);
        if (!Authorized())
            return ApiResponse<List<InternalUserDto>>.Fail("无权访问", 401);

        var ids = (req.UserIds ?? []).Where(x => x > 0).Distinct().Take(200).ToList();
        if (ids.Count == 0) return ApiResponse<List<InternalUserDto>>.Success([]);

        var users = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.UserId))
            .Select(u => new InternalUserDto
            {
                UserId = u.UserId,
                UserName = u.UserName,
                NickName = u.NickName,
                Status = u.Status,
                UserType = u.UserType,
            })
            .ToListAsync(ct);

        // UserDept 支持多部门：主部门优先（与 UserController.MapUser 一致），
        // 一次性批量查出后在内存分组，避免逐用户 N+1 查询。
        var deptRows = await (from ud in db.UserDepts.AsNoTracking()
                              join d in db.Depts.AsNoTracking() on ud.DeptId equals d.DeptId
                              where ids.Contains(ud.UserId)
                              orderby ud.UserId, ud.IsPrimary descending, ud.DeptId
                              select new { ud.UserId, ud.DeptId, d.DeptName })
                             .ToListAsync(ct);
        var primaryDept = deptRows.GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.First());
        // 一次查出部门树，用于按主部门推导归属公司（ParentId=0 的根节点），避免逐用户 N+1。
        var depts = await db.Depts.AsNoTracking()
            .Select(d => new { d.DeptId, d.ParentId, d.DeptName })
            .ToListAsync(ct);
        var deptById = depts.ToDictionary(d => d.DeptId);

        foreach (var user in users)
        {
            if (primaryDept.TryGetValue(user.UserId, out var dept))
            {
                user.DeptId = dept.DeptId;
                user.DeptName = dept.DeptName;
                var seen = new HashSet<long>();
                var cur = deptById.GetValueOrDefault(dept.DeptId);
                while (cur is not null && seen.Add(cur.DeptId))
                {
                    if (cur.ParentId == 0) { user.CompanyName = cur.DeptName; break; }
                    cur = deptById.GetValueOrDefault(cur.ParentId);
                }
            }
        }

        return ApiResponse<List<InternalUserDto>>.Success(users, "ok");
    }

    /// <summary>
    /// 查询指定 UMC 用户的生效权限策略（数据范围 + 字段权限）。
    /// 供 WMS 等下游把「只读诊断」换成 UMC 的真实策略；仍用内部密钥鉴权，
    /// 调用方必须传真实终端用户 ID，不能传服务账号，否则拿到的将是全量范围。
    /// </summary>
    [HttpPost("effective-policy")]
    public async Task<ApiResponse<InternalEffectivePolicyDto>> GetEffectivePolicy(
        [FromBody] InternalEffectivePolicyRequest req, CancellationToken ct)
    {
        if (SharedSecret is null)
            return ApiResponse<InternalEffectivePolicyDto>.Fail(NotConfigured, 401);
        if (!Authorized())
            return ApiResponse<InternalEffectivePolicyDto>.Fail("无权访问", 401);
        if (req is null || req.UserId <= 0)
            return ApiResponse<InternalEffectivePolicyDto>.Fail("用户 ID 无效", 400);

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == req.UserId, ct);
        if (user is null)
            return ApiResponse<InternalEffectivePolicyDto>.Fail("用户不存在", 404);

        var principal = await BuildPrincipalAsync(user, ct);
        var scope = await dataScope.ResolveAsync(principal, ct);
        return ApiResponse<InternalEffectivePolicyDto>.Success(new InternalEffectivePolicyDto
        {
            UserId = user.UserId,
            Scope = scope.Scope,
            All = scope.All,
            OnlySelf = scope.OnlySelf,
            DeptIds = scope.DeptIds.OrderBy(x => x).ToList(),
            CanViewSensitive = sensitive.CanViewSensitive(principal),
        });
    }

    /// <summary>按 UMC DataScope 返回该用户可见的用户 ID 集合，供下游数据范围过滤。</summary>
    [HttpPost("scoped-user-ids")]
    public async Task<ApiResponse<InternalScopedUsersDto>> GetScopedUserIds(
        [FromBody] InternalEffectivePolicyRequest req, CancellationToken ct)
    {
        if (SharedSecret is null)
            return ApiResponse<InternalScopedUsersDto>.Fail(NotConfigured, 401);
        if (!Authorized())
            return ApiResponse<InternalScopedUsersDto>.Fail("无权访问", 401);
        if (req is null || req.UserId <= 0)
            return ApiResponse<InternalScopedUsersDto>.Fail("用户 ID 无效", 400);

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == req.UserId, ct);
        if (user is null)
            return ApiResponse<InternalScopedUsersDto>.Fail("用户不存在", 404);

        var principal = await BuildPrincipalAsync(user, ct);
        var resolved = await dataScope.ResolveAsync(principal, ct);
        var userIds = await dataScope.GetScopedUserIdsAsync(principal, ct);
        return ApiResponse<InternalScopedUsersDto>.Success(new InternalScopedUsersDto
        {
            UserId = user.UserId,
            All = userIds is null,
            Scope = resolved.Scope,
            DeptIds = resolved.DeptIds.OrderBy(x => x).ToList(),
            UserIds = userIds?.OrderBy(x => x).ToList() ?? new(),
        });
    }

    /// <summary>按 UMC 现行规则重建用户 principal，权限 claim 与登录/Token 派生保持一致。</summary>
    private async Task<ClaimsPrincipal> BuildPrincipalAsync(User user, CancellationToken ct)
    {
        var roles = await (from ur in db.UserRoles.AsNoTracking()
                           join r in db.Roles.AsNoTracking() on ur.RoleId equals r.RoleId
                           where ur.UserId == user.UserId
                           select r).ToListAsync(ct);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.UserId.ToString()),
            new(ClaimTypes.Name, user.UserName),
        };
        foreach (var role in roles) claims.Add(new(ClaimTypes.Role, role.RoleKey));

        List<string> permissions;
        if (roles.Any(r => r.RoleKey == "admin"))
        {
            permissions = ["*:*:*"];
        }
        else
        {
            var roleIds = roles.Select(r => r.RoleId).ToList();
            var menuIds = await db.RoleMenus.AsNoTracking()
                .Where(rm => roleIds.Contains(rm.RoleId))
                .Select(rm => rm.MenuId).Distinct().ToListAsync(ct);
            permissions = await db.Menus.AsNoTracking()
                .Where(m => menuIds.Contains(m.MenuId) && m.MenuType != "M"
                            && m.Permission != null && m.Permission != "")
                .Select(m => m.Permission!).Distinct().ToListAsync(ct);
        }
        foreach (var permission in permissions) claims.Add(new("permission", permission));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "InternalPolicy"));
    }

    /// <summary>零售域邀请注册：在 UMC 建号并同步到 Keycloak</summary>
    [HttpPost("retail")]
    public async Task<ApiResponse<object?>> CreateForRetail(
        [FromBody] InternalCreateUserRequest req, CancellationToken ct)
    {
        if (SharedSecret is null) return ApiResponse<object?>.Fail(NotConfigured, 403);
        if (!Authorized()) return ApiResponse<object?>.Fail("无权访问", 403);

        var userName = (req.UserName ?? string.Empty).Trim();
        if (userName.Length < 3)
            return ApiResponse<object?>.Fail("用户名至少 3 位", 400);
        if (string.IsNullOrEmpty(req.Password) || req.Password.Length < 8)
            return ApiResponse<object?>.Fail("密码至少 8 位", 400);

        // 用户类型白名单：零售邀约默认 partner（店面会员），也允许显式 customer；
        // 绝不允许经内部接口建 employee——那会污染 OA 通讯录，是 ADR-010 的红线。
        var userType = string.IsNullOrWhiteSpace(req.UserType) ? UserTypes.Partner : req.UserType.Trim().ToLowerInvariant();
        if (!UserTypes.IsRetailAllowed(userType))
            return ApiResponse<object?>.Fail("用户类型只能是 customer 或 partner", 400);

        if (await db.Users.AnyAsync(u => u.UserName == userName, ct))
            return ApiResponse<object?>.Fail("用户名已被占用", 409);

        var user = new User
        {
            UserName = userName,
            NickName = string.IsNullOrWhiteSpace(req.NickName) ? userName : req.NickName.Trim(),
            Email = req.Email ?? string.Empty,
            PhoneNumber = req.PhoneNumber,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(req.Password),
            Status = 1,
            UserType = userType,       // customer/partner 都不进员工目录
            Source = req.Source ?? "retail",
            CreateTime = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        // 等待 Keycloak 建号（零售方马上要拿 kcSub 写成员关系，不能 fire-and-forget）
        await keycloak.SyncUserAsync(user, ct);
        var kcSub = await db.Users.Where(u => u.UserId == user.UserId)
            .Select(u => u.KcSub).FirstOrDefaultAsync(ct);

        if (keycloak.Enabled && string.IsNullOrEmpty(kcSub))
        {
            // Keycloak 建号失败：回滚 UMC 用户，避免"UMC 有、Keycloak 没有"的半成品
            db.Users.Remove(user);
            await db.SaveChangesAsync(ct);
            logger.LogWarning("零售建号失败（Keycloak 未成功），已回滚 UserName={UserName}", userName);
            return ApiResponse<object?>.Fail("建号失败：Keycloak 不可用，请稍后重试", 502);
        }

        // 同步登录密码到 Keycloak（SyncUserAsync 只同步基础信息，不含密码）
        if (keycloak.Enabled)
            await keycloak.ResetPasswordAsync(user.UserId, user.UserName, req.Password, ct);

        logger.LogInformation("零售用户已登记 UserId={UserId} UserName={UserName} KcSub={KcSub}",
            user.UserId, user.UserName, kcSub);

        return ApiResponse<object?>.Success(new { userId = user.UserId, kcSub, userName = user.UserName });
    }

    /// <summary>
    /// 迁移用：把已在 Keycloak 存在的账号登记进 UMC（不设密码）。
    ///
    /// 用于 ADR-010 改造前的存量零售用户——他们已有 Keycloak 账号，
    /// 这里只补 UMC 侧的用户记录，密码留空（随机哈希），需管理员重置后才能登 UMC。
    /// </summary>
    [HttpPost("adopt")]
    public async Task<ApiResponse<object?>> AdoptExisting(
        [FromBody] InternalAdoptUserRequest req, CancellationToken ct)
    {
        if (SharedSecret is null) return ApiResponse<object?>.Fail(NotConfigured, 403);
        if (!Authorized()) return ApiResponse<object?>.Fail("无权访问", 403);

        var userName = (req.UserName ?? string.Empty).Trim();
        if (userName.Length == 0)
            return ApiResponse<object?>.Fail("用户名不能为空", 400);
        if (string.IsNullOrEmpty(req.KcSub))
            return ApiResponse<object?>.Fail("kcSub 不能为空", 400);

        // 与建号接口一致：内部通道只允许 customer/partner，禁止借存量接管建 employee。
        var adoptType = string.IsNullOrWhiteSpace(req.UserType) ? UserTypes.Customer : req.UserType.Trim().ToLowerInvariant();
        if (!UserTypes.IsRetailAllowed(adoptType))
            return ApiResponse<object?>.Fail("用户类型只能是 customer 或 partner", 400);

        var existing = await db.Users.FirstOrDefaultAsync(u => u.UserName == userName, ct);
        if (existing is not null)
        {
            // 幂等：已存在就只补齐 kcSub / 来源
            existing.KcSub ??= req.KcSub;
            existing.Source = string.IsNullOrEmpty(existing.Source) ? (req.Source ?? "retail") : existing.Source;
            // 存量接管时经常缺手机号（旧流程把手机号当成一次性校验值后丢弃），
            // 允许后续补一次：只在本地为空时写入，不覆盖已有值。
            if (string.IsNullOrWhiteSpace(existing.PhoneNumber) && !string.IsNullOrWhiteSpace(req.PhoneNumber))
                existing.PhoneNumber = req.PhoneNumber;
            await db.SaveChangesAsync(ct);
            return ApiResponse<object?>.Success(new { userId = existing.UserId, kcSub = existing.KcSub, adopted = false });
        }

        var user = new User
        {
            UserName = userName,
            NickName = string.IsNullOrWhiteSpace(req.NickName) ? userName : req.NickName.Trim(),
            Email = req.Email ?? string.Empty,
            PhoneNumber = req.PhoneNumber,
            // 随机密码：无法猜解，管理员重置后才能用 UMC 登录
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N")),
            Status = req.Status,
            UserType = adoptType,
            Source = req.Source ?? "retail",
            KcSub = req.KcSub,
            CreateTime = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("已接管存量用户 UserId={UserId} UserName={UserName}", user.UserId, user.UserName);
        return ApiResponse<object?>.Success(new { userId = user.UserId, kcSub = user.KcSub, adopted = true });
    }
}
