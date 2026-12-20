using System.Security.Claims;
using OctopusCommon.Seeding;
using OctopusCommon.Services;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Services;

/// <summary>
/// CRM 客户数据范围与字段脱敏的唯一事实源（YE-25）。
///
/// - admin / yiyi_admin：全量、明文、审计可见；
/// - 其他登录用户：仅本人专属客户 + 公海 + 公司客户，他人 private 不可见；
/// - 联系人电话/邮箱默认脱敏，明文只能通过带理由的 reveal 端点获取并留痕。
/// </summary>
public class CustomerScopeService(IHttpContextAccessor http, UmcUserService umc)
{
    public sealed record ContactView(
        long ContactId,
        string Name,
        string? Title,
        string? Phone,
        string? Email,
        bool IsPrimary,
        bool IsMasked);

    public long CurrentUserId =>
        long.TryParse(http.HttpContext?.User?.FindFirst("sub")?.Value, out var id) ? id : 0;

    public string CurrentUserName =>
        http.HttpContext?.User?.FindFirst("name")?.Value ?? $"user{CurrentUserId}";

    private HashSet<string> Roles()
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true) return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return principal.FindAll("role").Select(c => c.Value)
            .Concat(principal.FindAll(ClaimTypes.Role).Select(c => c.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>全局 admin 才可跨公司全量；yiyi_admin 只是本集团租户管理员。</summary>
    public bool IsGlobalAdmin => Roles().Contains("admin");
    public bool IsTenantAdmin => !IsGlobalAdmin && Roles().Contains(DemoCompanyProfile.YiYouAdminRoleKey);
    /// <summary>历史“特权”口径：用于字段脱敏/写权限便利，但查询必须再走租户过滤。</summary>
    public bool IsAdmin => IsGlobalAdmin || IsTenantAdmin;

    private bool _tenantScopeLoaded;
    private HashSet<long> _tenantDeptIds = new();
    private HashSet<long> _tenantUserIds = new();
    private void EnsureTenantScope()
    {
        if (_tenantScopeLoaded || !IsTenantAdmin) return;
        _tenantScopeLoaded = true;
        try
        {
            var scope = umc.GetScopedUserIdsAsync(CurrentUserId).GetAwaiter().GetResult();
            // 租户管理员必须拿到明确范围；UMC 失败/返回全量时按空范围 fail-closed。
            if (scope is null || scope.All) return;
            _tenantDeptIds = scope.DeptIds?.ToHashSet() ?? new();
            _tenantUserIds = scope.UserIds.ToHashSet();
        }
        catch { /* 空范围 */ }
    }
    public HashSet<long> TenantDeptIds { get { EnsureTenantScope(); return _tenantDeptIds; } }
    public HashSet<long> TenantUserIds { get { EnsureTenantScope(); return _tenantUserIds; } }

    public bool IsInTenant(CrmCustomer customer) =>
        !IsTenantAdmin ||
        (customer.OwnerDeptId.HasValue && TenantDeptIds.Contains(customer.OwnerDeptId.Value)) ||
        (customer.OwnerUserId.HasValue && TenantUserIds.Contains(customer.OwnerUserId.Value));

    /// <summary>列表可见：管理员全量；业务员=本人 + 公海 + 公司客户。</summary>
    public bool CanSee(CrmCustomer c)
    {
        if (IsGlobalAdmin) return true;
        if (IsTenantAdmin) return IsInTenant(c);
        return c.OwnerUserId == null
            || c.OwnerUserId == CurrentUserId
            || string.Equals(c.OwnershipType, DemoCompanyProfile.CustomerOwnershipTypes.Company, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>写操作：管理员或负责人本人；公海客户需先领取。</summary>
    public bool CanManage(CrmCustomer c) => IsGlobalAdmin
        || (IsTenantAdmin ? IsInTenant(c) : c.OwnerUserId == CurrentUserId);

    public bool CanClaim(CrmCustomer c) => !IsAdmin && c.OwnerUserId == null;

    public static string MaskPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return string.Empty;
        var digits = phone.Trim();
        if (digits.Length <= 7) return new string('*', digits.Length);
        return $"{digits[..3]}****{digits[^4..]}";
    }

    public static string? MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var at = email.IndexOf('@');
        if (at <= 0) return "***";
        var head = email[..at];
        return $"{head[..1]}***{email[at..]}";
    }

    /// <summary>默认脱敏；reveal=true 且调用方通过审计端点时才返回明文。</summary>
    public ContactView ToContactView(CrmContact c, bool reveal = false) => new(
        c.ContactId,
        c.Name,
        c.Title,
        reveal ? c.Phone : MaskPhone(c.Phone),
        reveal ? c.Email : MaskEmail(c.Email),
        c.IsPrimary,
        !reveal);
}
