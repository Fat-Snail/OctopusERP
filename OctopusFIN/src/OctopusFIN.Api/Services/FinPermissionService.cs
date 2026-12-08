using OctopusCommon.Security;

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

    /// <summary>记账员（UMC editor）：录入与过账 + 全面只读台账</summary>
    private static readonly string[] Bookkeeper =
    [
        VoucherRead, VoucherWrite, VoucherPost,
        AccountRead, PeriodRead, ReportRead,
        TaxRead, BankRead, ArRead, ApRead, ProfitCenterRead,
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
/// FIN 权限解析：只依赖 UMC 平台角色，暂无本地角色体系。
/// 将来要区分「会计 / 出纳 / 财务主管」时，补一张本地用户角色镜像表并覆写
/// <see cref="SystemPermissionService.GetLocalRolesAsync"/> 即可，判定链路不用改。
/// </summary>
public class FinPermissionService(IHttpContextAccessor http)
    : SystemPermissionService(http)
{
    protected override IReadOnlyDictionary<string, string[]> PlatformRolePermissions
        => FinPermissions.PlatformRoleMap;

    // 财务不是全员系统：无可识别角色时不给任何权限（fail-closed）
    protected override string[] FallbackPermissions => [];
}
