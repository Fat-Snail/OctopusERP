using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using OctopusCommon.Seeding;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using OctopusCommon.Security;
using OctopusUMC.Api.DTOs;
using OctopusUMC.Api.Services;
using OctopusUMC.Infrastructure.Persistence;
using System.Security.Claims;
using System.Text.Json;

namespace OctopusUMC.Api.Controllers;

/// <summary>账户认证接口</summary>
[ApiController]
[Route("api/account")]
public class AccountController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly IEmailService _email;
    private readonly IMemoryCache _cache;
    private readonly IDistributedCache _distributedCache;
    private readonly SmsService _sms;
    private readonly KeycloakUserSyncDispatcher _keycloakSync;
    private readonly UserSyncService _userSync;
    private readonly RetailProfileSyncService _retailProfile;
    private readonly LogoutNotifier _logoutNotifier;

    public AccountController(ApplicationDbContext context, IEmailService email, IMemoryCache cache,
        IDistributedCache distributedCache, SmsService sms,
        KeycloakUserSyncDispatcher keycloakSync, UserSyncService userSync, RetailProfileSyncService retailProfile,
        LogoutNotifier logoutNotifier)
    {
        _context = context;
        _email = email;
        _cache = cache;
        _distributedCache = distributedCache;
        _sms = sms;
        _keycloakSync = keycloakSync;
        _userSync = userSync;
        _retailProfile = retailProfile;
        _logoutNotifier = logoutNotifier;
    }

    /// <summary>登录（颁发 Cookie）</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<ApiResponse<LoginResponse>> Login([FromBody] LoginRequest request)
    {
        // 纵深防御：显式拒绝空/空白密码。
        // 历史漏洞：重置密码接口未校验长度，把 BCrypt("") 写进了库，
        // 结果任何人用空密码就能登录并拿到会话 Cookie（实测复现）。
        if (string.IsNullOrWhiteSpace(request.Password))
            return ApiResponse<LoginResponse>.Fail("用户名或密码错误", 401);

        var user = _context.Users.FirstOrDefault(u => u.UserName == request.UserName);
        if (user == null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            return ApiResponse<LoginResponse>.Fail("用户名或密码错误", 401);

        if (user.Status != 1)
            return ApiResponse<LoginResponse>.Fail("账号已被禁用", 403);

        // 通过 UserRole 关联表查询角色
        var roleIds = _context.UserRoles.Where(ur => ur.UserId == user.UserId).Select(ur => ur.RoleId).ToList();
        var userRoles = _context.Roles.Where(r => roleIds.Contains(r.RoleId)).ToList();

        // 计算权限标识：与 OIDC token 共用同一解析器，避免登录与 token 两套口径
        var permissions = UserPermissionResolver.Resolve(_context, user.UserId);

        // 将权限写入 Cookie Claims，供 HasPermissionAttribute 直接读取（零 DB 开销）
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.UserId.ToString()),
            new(ClaimTypes.Name, user.UserName),
        };
        foreach (var role in userRoles) claims.Add(new(ClaimTypes.Role, role.RoleKey));
        foreach (var perm in permissions) claims.Add(new("permission", perm));

        var identity = new ClaimsIdentity(claims, "Cookies");
        await HttpContext.SignInAsync("Cookies", new ClaimsPrincipal(identity));

        // 跨系统登出信号：通知所有 localhost 子系统「当前 UMC 身份已切换为此用户」
        CrossSystemSessionSignal.Write(Response, user.UserId);

        // 记录访问日志
        _context.LoginInfos.Add(new OctopusUMC.Core.Domain.Entities.LoginInfo
        {
            UserName = user.UserName,
            Ipaddr = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            LoginLocation = "内网IP",
            Browser = Request.Headers.UserAgent.ToString().Split(' ')[0],
            Os = "Unknown",
            Status = 1,
            Msg = "登录成功",
            LoginTime = DateTime.UtcNow
        });
        _context.SaveChanges();

        var loginDeptId = await _context.UserDepts
            .Where(ud => ud.UserId == user.UserId)
            .OrderByDescending(ud => ud.IsPrimary)
            .Select(ud => (long?)ud.DeptId)
            .FirstOrDefaultAsync();
        var (loginTenantId, loginTenant) = ResolveCompany(loginDeptId);
        var loginScope = userRoles.Any(r => r.RoleKey == "admin") ? "全局管理员"
            : userRoles.Any(r => r.RoleKey == DemoCompanyProfile.YiYouAdminRoleKey) ? "本集团租户管理员"
            : "本人及公海数据";

        return ApiResponse<LoginResponse>.Success(new LoginResponse
        {
            UserId = user.UserId,
            UserName = user.UserName,
            NickName = user.NickName,
            Avatar = user.Avatar,
            Email = user.Email,
            PhoneNumber = user.PhoneNumber,
            Sex = user.Sex,
            Roles = userRoles.Select(r => r.RoleKey).ToList(),
            Permissions = permissions,
            TenantId = loginTenantId,
            Tenant = loginTenant,
            Dept = ResolveDeptName(loginDeptId),
            ScopeLabel = loginScope,
        }, "登录成功");
    }

    /// <summary>登出</summary>
    [HttpPost("logout")]
    public async Task<ApiResponse<object?>> Logout()
    {
        // 先取当前用户（SignOut 后 Principal 清空）
        var userId = long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;
        await HttpContext.SignOutAsync("Cookies");
        CrossSystemSessionSignal.WriteSignedOut(Response);
        if (userId > 0) await _logoutNotifier.NotifyAsync(userId);
        return ApiResponse<object?>.Success(null, "退出成功");
    }

    /// <summary>忘记密码（发送重置邮件）</summary>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    public async Task<ApiResponse<object?>> ForgotPassword([FromBody] ForgotPasswordRequest request)
    {
        var user = _context.Users.FirstOrDefault(u => u.Email == request.Email);
        if (user is null)
            return ApiResponse<object?>.Fail("未找到该邮箱对应的账户", 404);

        var token = Guid.NewGuid().ToString("N");
        _cache.Set($"pwd_reset:{token}", user.UserId, TimeSpan.FromMinutes(30));

        var frontendBase = "http://localhost:5173";
        var resetLink = $"{frontendBase}/reset-password?token={token}";
        var html = $@"<p>您好 {user.NickName}，</p>
<p>请点击以下链接重置密码（链接 30 分钟内有效）：</p>
<p><a href=""{resetLink}"">{resetLink}</a></p>
<p>如果您没有发起此请求，请忽略本邮件。</p>";

        await _email.SendAsync(user.Email, user.NickName, "重置您的 OctopusERP 密码", html);

        // FR-09：账户有手机号时同步下发短信提醒（不含 token 明文，敏感链接仍走邮件）
        if (!string.IsNullOrWhiteSpace(user.PhoneNumber))
            await _sms.SendNotificationAsync(user.PhoneNumber, "reset_password",
                "您提交了 OctopusERP 密码重置申请，重置链接已发送至邮箱，如非本人操作请忽略。");

        return ApiResponse<object?>.Success(null, "重置邮件已发送，请查收");
    }

    /// <summary>重置密码（凭邮件 token）</summary>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    public ApiResponse<object?> ResetPassword([FromBody] SelfResetPasswordRequest request)
    {
        if (!_cache.TryGetValue($"pwd_reset:{request.Token}", out long userId))
            return ApiResponse<object?>.Fail("重置链接已失效或不存在", 400);

        var user = _context.Users.FirstOrDefault(u => u.UserId == userId);
        if (user is null)
            return ApiResponse<object?>.Fail("用户不存在", 404);

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        _context.SaveChanges();
        _cache.Remove($"pwd_reset:{request.Token}");
        return ApiResponse<object?>.Success(null, "密码已重置");
    }

    /// <summary>获取当前登录用户信息（P1 热点缓存：umc:user:perms:{userId}，TTL 5 分钟，角色变更主动失效）</summary>
    [HttpGet("me")]
    [Authorize]
    public async Task<ApiResponse<LoginResponse>> Me()
    {
        var userId = long.Parse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "0");
        var cacheKey = $"umc:user:perms:{userId}";
        var cached = await _distributedCache.GetStringAsync(cacheKey);
        if (!string.IsNullOrEmpty(cached))
        {
            var hit = JsonSerializer.Deserialize<LoginResponse>(cached);
            if (hit != null) return ApiResponse<LoginResponse>.Success(hit);
        }

        var user = await _context.Users.FirstOrDefaultAsync(u => u.UserId == userId);
        if (user == null) return ApiResponse<LoginResponse>.Fail("用户不存在", 404);

        // 通过 UserRole 关联表查询角色
        var roleIds = await _context.UserRoles.Where(ur => ur.UserId == user.UserId).Select(ur => ur.RoleId).ToListAsync();
        var userRoles = await _context.Roles.Where(r => roleIds.Contains(r.RoleId)).ToListAsync();

        var permissions = await UserPermissionResolver.ResolveAsync(_context, user.UserId);

        var primaryDeptId = await _context.UserDepts
            .Where(ud => ud.UserId == user.UserId)
            .OrderByDescending(ud => ud.IsPrimary)
            .Select(ud => (long?)ud.DeptId)
            .FirstOrDefaultAsync();
        var (tenantId, tenant) = ResolveCompany(primaryDeptId);

        var response = new LoginResponse
        {
            UserId = user.UserId,
            UserName = user.UserName,
            NickName = user.NickName,
            Avatar = user.Avatar,
            Email = user.Email,
            PhoneNumber = user.PhoneNumber,
            Sex = user.Sex,
            Roles = userRoles.Select(r => r.RoleKey).ToList(),
            Permissions = permissions,
            TenantId = tenantId,
            Tenant = tenant,
            Dept = ResolveDeptName(primaryDeptId),
            ScopeLabel = userRoles.Any(r => r.RoleKey == "admin") ? "全局管理员"
                : userRoles.Any(r => r.RoleKey == DemoCompanyProfile.YiYouAdminRoleKey) ? "本集团租户管理员"
                : "本人及公海数据",
        };
        await _distributedCache.SetStringAsync(cacheKey, JsonSerializer.Serialize(response),
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5) });

        return ApiResponse<LoginResponse>.Success(response);
    }

    /// <summary>修改本人资料（昵称/手机/邮箱/性别/头像）— 修复前端「保存资料」调用的 PUT /api/account/me</summary>
    [HttpPut("me")]
    [Authorize]
    public ApiResponse<object?> UpdateProfile([FromBody] UpdateProfileRequest request)
    {
        var userId = long.Parse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "0");
        var user = _context.Users.FirstOrDefault(u => u.UserId == userId);
        if (user == null) return ApiResponse<object?>.Fail("用户不存在", 404);

        var name = (request.NickName ?? string.Empty).Trim();
        if (name.Length == 0) return ApiResponse<object?>.Fail("昵称不能为空", 400);

        user.NickName = name;
        if (request.PhoneNumber is not null)
            user.PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();
        if (request.Email is not null)
            user.Email = request.Email.Trim();
        if (!string.IsNullOrWhiteSpace(request.Sex))
            user.Sex = request.Sex;
        if (!string.IsNullOrWhiteSpace(request.Avatar))
            user.Avatar = request.Avatar;
        _context.SaveChanges();

        // 让 /account/me 缓存返回最新资料
        InvalidateUserPermsCache(_distributedCache, user.UserId);

        // 下发到下游：Keycloak 属性 / OA 通讯录（仅员工）/ 零售域快照（仅客户）
        _ = _keycloakSync.SyncUserAsync(user);
        if (string.Equals(user.UserType, "employee", StringComparison.OrdinalIgnoreCase))
        {
            _ = _userSync.NotifyUserChangedAsync(new UserSyncPayload
            {
                UserId = user.UserId,
                UserName = user.UserName,
                NickName = user.NickName,
                Email = user.Email,
                PhoneNumber = user.PhoneNumber,
                Status = user.Status,
                UserType = user.UserType,
            });
        }
        if (!string.IsNullOrEmpty(user.KcSub))
            _ = _retailProfile.NotifyProfileChangedAsync(user.KcSub, user.UserName, user.NickName, user.PhoneNumber);

        return ApiResponse<object?>.Success(null, "资料已更新");
    }

    /// <summary>修改本人密码（校验旧密码）— 修复前端「修改密码」调用</summary>
    [HttpPut("password")]
    [Authorize]
    public ApiResponse<object?> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
            return ApiResponse<object?>.Fail("新密码至少 8 位", 400);
        if (request.OldPassword == request.NewPassword)
            return ApiResponse<object?>.Fail("新密码不能与当前密码相同", 400);

        var userId = long.Parse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "0");
        var user = _context.Users.FirstOrDefault(u => u.UserId == userId);
        if (user == null) return ApiResponse<object?>.Fail("用户不存在", 404);

        if (!BCrypt.Net.BCrypt.Verify(request.OldPassword ?? string.Empty, user.PasswordHash))
            return ApiResponse<object?>.Fail("当前密码错误", 400);

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        _context.SaveChanges();

        // 同步到 Keycloak（独立作用域，fire-and-forget）
        _ = _keycloakSync.ResetPasswordAsync(user.UserId, user.UserName, request.NewPassword);

        return ApiResponse<object?>.Success(null, "密码修改成功，请重新登录");
    }

    /// <summary>失效指定用户的权限缓存（P1：用户角色分配 / 角色菜单变更时调用）</summary>
    public static void InvalidateUserPermsCache(IDistributedCache cache, long userId)
        => cache.Remove($"umc:user:perms:{userId}");

    private static (long? CompanyId, string CompanyName) ResolveCompany(long? deptId)
    {
        if (deptId is not { } id || id <= 0) return (null, string.Empty);
        var byId = DemoCompanyProfile.Departments.ToDictionary(d => d.Id);
        (long Id, long ParentId, string Name, int Order)? cur = byId.GetValueOrDefault(id);
        while (cur is not null)
        {
            if (cur.Value.ParentId == 0) return (cur.Value.Id, cur.Value.Name);
            cur = byId.GetValueOrDefault(cur.Value.ParentId);
        }
        return (null, string.Empty);
    }

    private static string? ResolveDeptName(long? deptId)
        => deptId.HasValue ? DemoCompanyProfile.Departments.FirstOrDefault(d => d.Id == deptId.Value).Name : null;
}
