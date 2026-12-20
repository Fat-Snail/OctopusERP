using System.Security.Claims;
using OctopusCommon.Seeding;
using OctopusCommon.Security;
using OctopusCommon.Services;

namespace OctopusOMS.Api.Services;

/// <summary>
/// OMS 权限码与「角色 → 权限」映射（服务端唯一事实源）。
///
/// 背景：OMS 各控制器只有类级 <c>[Authorize]</c>，任何登录员工都能改订单、
/// 调库存、审批售后与退款、编辑订单规则/风控黑名单/渠道同步配置。
///
/// 设计取舍（与 WMS/CRM/MES 一致）：
/// - **读端点保持登录即可**：订单查询、库存看板、渠道诊断是日常动作。
/// - **履约作业**（订单、库存、售后处理）给业务岗（UMC <c>editor</c>）。
/// - **退款审批**（<c>oms:refund:approve</c>）单独一档，当前仅 admin：
///   售后审批会触发退款与财务影响，等 OMS 有本地角色后拆给「售后主管」。
/// - **规则/风控/渠道配置**仅 admin——它们改变的是「所有人怎么被对待」，
///   属于策略层，不应由执行岗修改。
/// - <c>webhook</c>（渠道回调）与 <c>/api/plm/products</c>（批量读）不参与用户权限。
/// </summary>
public static class OmsPermissions
{
    public const string All = SystemPermissionService.Wildcard;

    // 履约作业（editor）
    public const string OrderManage = "oms:order:manage";
    public const string InventoryManage = "oms:inventory:manage";
    public const string AfterSaleManage = "oms:aftersale:manage";
    public const string CatalogManage = "oms:catalog:manage";

    // 策略与资金（当前仅 admin）
    public const string RefundApprove = "oms:refund:approve";
    public const string RuleManage = "oms:rule:manage";
    public const string RiskManage = "oms:risk:manage";
    public const string ChannelManage = "oms:channel:manage";

    private static readonly string[] Fulfillment =
    [
        OrderManage, InventoryManage, AfterSaleManage, CatalogManage,
    ];

    public static readonly IReadOnlyDictionary<string, string[]> PlatformRoleMap =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["editor"] = Fulfillment,
            ["common"] = [],
            ["customer"] = [],
            ["supplier"] = [],
        };
}

/// <summary>OMS 权限解析（现阶段只看 UMC 平台角色）。</summary>
public class OmsPermissionService(IHttpContextAccessor http, UmcUserService? umc = null)
    : SystemPermissionService(http)
{
    protected override IReadOnlyDictionary<string, string[]> PlatformRolePermissions
        => OmsPermissions.PlatformRoleMap;

    protected override string[] FallbackPermissions => [];

    /// <summary>
    /// 当前请求强制的订单数据范围用户 ID（服务端事实源，不接受前端传参覆盖）。
    /// 返回非 null 时，订单列表/详情/履约只允许 CreatedBy == 该值；null 表示全量。
    ///
    /// 判定口径（与 FIN 的 sales 视角对齐，见 BiController）：
    /// - <c>admin</c> / <c>yiyi_admin</c>（集团租户管理员）→ 全量；
    /// - <c>yiyi_sales</c>（易尤业务员，契约 DataScope=4 仅本人）→ 当前 sub，仅本人；
    /// - 其余角色 → 全量（保持存量账号与既有测试行为不变）。
    ///
    /// 为何不读 UMC effective-policy：李四同时挂 common(4)+editor(3)+yiyi_sales(4)，
    /// UMC 按 Min() 合并会得 3（本部门），放不到「仅本人」；而 OMS 订单无部门维度，
    /// 故直接以显式的 yiyi_sales 角色判定，语义确定且不依赖跨系统调用。
    /// </summary>
    public long? ScopedUserId()
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true) return null;

        var roles = principal.FindAll("role").Select(c => c.Value)
            .Concat(principal.FindAll(ClaimTypes.Role).Select(c => c.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (roles.Contains("admin") || roles.Contains(DemoCompanyProfile.YiYouAdminRoleKey))
            return null;
        if (roles.Contains(DemoCompanyProfile.YiYouSalesRoleKey))
            return ReadUserId(principal);
        return null;
    }

    /// <summary>
    /// 服务端强制订单数据范围（CreatedBy 集合）。null=不限；空集合=无权限。
    /// admin 不限；yiyi_sales 只本人；yiyi_admin 按 UMC 数据范围（本部门/下级部门用户）过滤。
    /// 其它角色保持历史行为。UMC 不可用时对租户管理员 fail-closed 返回空集合。
    /// </summary>
    public async Task<IReadOnlyList<long>?> ScopedUserIdsAsync(CancellationToken ct = default)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true) return null;
        var roles = principal.FindAll("role").Select(c => c.Value)
            .Concat(principal.FindAll(ClaimTypes.Role).Select(c => c.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var userId = ReadUserId(principal);
        if (userId is null) return Array.Empty<long>();
        if (roles.Contains("admin")) return null;
        if (roles.Contains(DemoCompanyProfile.YiYouSalesRoleKey)) return new[] { userId.Value };
        if (roles.Contains(DemoCompanyProfile.YiYouAdminRoleKey))
        {
            var scope = umc is null ? null : await umc.GetScopedUserIdsAsync(userId.Value, ct);
            if (scope is null) return Array.Empty<long>();
            return scope.All ? null : scope.UserIds.ToList();
        }
        return null;
    }
}
