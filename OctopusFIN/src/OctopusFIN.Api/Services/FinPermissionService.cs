using Microsoft.EntityFrameworkCore;
using OctopusCommon.Security;
using OctopusFIN.Api.Persistence;

namespace OctopusFIN.Api.Services;

/// <summary>
/// FIN 权限码与「角色 → 权限」映射（服务端唯一事实源）。
///
/// 背景：FIN 此前只有类级 <c>[Authorize]</c>，任何登录员工都能新增/过账/作废凭证、
/// 关账反关账、维护会计科目、发起税务申报与红冲、做银行对账——等于财务系统
/// 对全员开放写权限。财务不是全员日常系统，必须收紧。
///
/// 设计取舍（与 OA 的 <c>OaPermissions</c> 同一套约定）：
/// - 权限码留在 FIN 本地，不进 UMC <c>sys_menu</c>；UMC 继续只管身份与平台角色。
/// - <c>admin</c> 全量（通配），与 UMC 的 <c>*:*:*</c> 语义对齐。
/// - <c>editor</c> 视为「记账员」：可做凭证录入与过账、看各类台账，
///   但不能作废、关账、改科目、报税、红冲、对账、登记收付款——这些都涉及
///   资金事实或期间锁定，属于财务主管动作。
/// - <c>common</c> 兜底为**空集**：普通员工不该访问财务数据。这里刻意不像 OA
///   那样给日常三件套，因为 OA 的空集会让全员无法办公，而 FIN 的空集不影响任何人。
/// - <c>customer/supplier</c> 不给任何财务权限（门户走 CRM，不走 FIN）。
/// </summary>
public static class FinPermissions
{
    public const string All = SystemPermissionService.Wildcard;

    // ── 凭证 ────────────────────────────────────────────
    public const string VoucherRead = "fin:voucher:read";
    public const string VoucherWrite = "fin:voucher:write";
    public const string VoucherPost = "fin:voucher:post";
    public const string VoucherVoid = "fin:voucher:void";

    // ── 科目 / 期间 / 报表 ───────────────────────────────
    public const string AccountRead = "fin:account:read";
    public const string AccountManage = "fin:account:manage";
    public const string PeriodRead = "fin:period:read";
    public const string PeriodClose = "fin:period:close";
    public const string ReportRead = "fin:report:read";

    // ── 税务 / 银行 ─────────────────────────────────────
    public const string TaxRead = "fin:tax:read";
    public const string TaxManage = "fin:tax:manage";
    public const string BankRead = "fin:bank:read";
    public const string BankManage = "fin:bank:manage";

    // ── 应收 / 应付（资金事实）───────────────────────────
    public const string ArRead = "fin:ar:read";
    public const string ArReceipt = "fin:ar:receipt";
    public const string ApRead = "fin:ap:read";
    public const string ApPayment = "fin:ap:payment";

    // ── 利润中心 / 组织 ─────────────────────────────────
    public const string ProfitCenterRead = "fin:profitcenter:read";
    public const string ProfitCenterManage = "fin:profitcenter:manage";

    // ── 角色化 BI / 成本核算 ────────────────────────────
    public const string BiCeo = "fin:bi:ceo";
    public const string BiSales = "fin:bi:sales";
    public const string BiAccountant = "fin:bi:accountant";
    public const string CostRead = "fin:cost:read";
    public const string CostManage = "fin:cost:manage";
    public const string FixedAssetRead = "fin:fixed-asset:read";
    public const string FixedAssetManage = "fin:fixed-asset:manage";
    public const string BudgetRead = "fin:budget:read";
    public const string BudgetManage = "fin:budget:manage";
    public const string ConsolidationRead = "fin:consolidation:read";
    public const string ConsolidationManage = "fin:consolidation:manage";

    /// <summary>集团总裁：经营全貌只读 + 成本查询（不涉及记账与资金动作）</summary>
    private static readonly string[] CeoRole =
    [
        BiCeo, ReportRead, CostRead, ArRead, ApRead, AccountRead, PeriodRead, ProfitCenterRead, FixedAssetRead, BudgetRead, ConsolidationRead,
    ];

    /// <summary>业务员：仅本人业绩看板（数据范围由服务端强制，不信任前端传参）</summary>
    private static readonly string[] SalesRole = [BiSales];

    /// <summary>会计：账务待办看板 + 记账权限 + 成本查询</summary>
    private static readonly string[] AccountantRole =
    [
        BiAccountant, CostRead,
        VoucherRead, VoucherWrite, VoucherPost,
        AccountRead, PeriodRead, ReportRead,
        TaxRead, BankRead, ArRead, ApRead, ProfitCenterRead, FixedAssetRead, FixedAssetManage, BudgetRead, BudgetManage, ConsolidationRead, ConsolidationManage,
    ];

    /// <summary>
    /// FIN 本地角色（fin_user_role 镜像表）→ 权限集合。
    /// 角色是数据视角，不是权限放大器：sales 只拿到自己的看板权限。
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> LocalRoleMap =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["ceo"] = CeoRole,
            ["sales"] = SalesRole,
            ["accountant"] = AccountantRole,
        };

    /// <summary>记账员（UMC editor）：录入与过账 + 全面只读台账</summary>
    private static readonly string[] Bookkeeper =
    [
        VoucherRead, VoucherWrite, VoucherPost,
        AccountRead, PeriodRead, ReportRead,
        TaxRead, BankRead, ArRead, ApRead, ProfitCenterRead, FixedAssetRead, FixedAssetManage, BudgetRead, BudgetManage,
        ConsolidationRead, ConsolidationManage,
    ];

    /// <summary>平台角色（UMC JWT role）→ 权限集合</summary>
    public static readonly IReadOnlyDictionary<string, string[]> PlatformRoleMap =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["editor"] = Bookkeeper,
            // common/customer/supplier：不给财务权限（兜底为空集）
            ["common"] = [],
            ["customer"] = [],
            ["supplier"] = [],
        };
}

/// <summary>
/// FIN 权限解析：平台角色（UMC JWT）+ 本地角色镜像表（fin_user_role）取并集。
/// 本地角色用于区分「总裁 / 业务员 / 会计」的数据视角；判定链路沿用基类，不用改。
/// db 可空：单元测试直接 new 时退化为「无本地角色」，既有行为零变化。
/// </summary>
public class FinPermissionService(IHttpContextAccessor http, FinDbContext? db = null)
    : SystemPermissionService(http)
{
    protected override IReadOnlyDictionary<string, string[]> PlatformRolePermissions
        => FinPermissions.PlatformRoleMap;

    protected override IReadOnlyDictionary<string, string[]> LocalRolePermissions
        => FinPermissions.LocalRoleMap;

    // 财务不是全员系统：无可识别角色时不给任何权限（fail-closed）
    protected override string[] FallbackPermissions => [];

    /// <summary>本地角色来源：按 UMC 用户 ID 查 fin_user_role 镜像表。</summary>
    protected override async Task<IReadOnlyList<string>> GetLocalRolesAsync(
        long? userId, CancellationToken ct = default)
    {
        if (db == null || userId is null) return [];
        var roles = await db.UserRoles
            .Where(r => r.UmcUserId == userId.Value && r.Status == "active")
            .Select(r => r.FinRole)
            .ToListAsync(ct);
        return roles;
    }

    /// <summary>
    /// 服务端数据范围：业务员（sales 视角）仅本人，返回其 UMC 用户 ID；
    /// 总裁/会计/无本地角色返回 null 表示全量。
    /// 与 BiService 的销售看板口径一致——数据视角来自本地角色镜像，不信任前端传参。
    /// </summary>
    public async Task<long?> GetScopedSalesRepIdAsync(long userId, CancellationToken ct = default)
    {
        var roles = await GetLocalRolesAsync(userId, ct);
        return roles.Any(r => string.Equals(r, OctopusCommon.Seeding.DemoCompanyProfile.FinRoles.Sales,
            StringComparison.OrdinalIgnoreCase)) ? userId : null;
    }
}
