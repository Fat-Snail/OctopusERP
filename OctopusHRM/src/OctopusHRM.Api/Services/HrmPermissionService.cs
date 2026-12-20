using OctopusCommon.Security;

namespace OctopusHRM.Api.Services;

/// <summary>
/// HRM 权限码与「角色 → 权限」映射（服务端唯一事实源）。
///
/// 背景：HRM 只有类级 <c>[Authorize]</c>，任何登录员工都能新建/离职员工档案、
/// 调整他人假期余额、创建 KPI、启动薪资核算并「审批发薪」——最后一步直接
/// 关联资金，风险最高。
///
/// 设计取舍：
/// - **读端点保持登录即可**（查考勤/查自己的假期与 KPI 是日常）。
/// - **写端点当前一律 admin**：UMC 平台角色里没有「HR 专员 / 薪酬岗」这一档，
///   把 <c>editor</c>（编辑员）当成 HR 权限既不准确也不安全，因此先全部收紧，
///   等 HRM 有本地角色表后再拆 <c>hr_specialist</c> / <c>payroll</c>。
/// - **KPI 提交不加门禁**：<c>PUT /api/kpi/{id}/submit</c> 是「评审人本人提交
///   自己的评分」，按 sub 定位操作人，收紧会把正常评审流程堵死。
/// - <c>POST /api/leave/consume</c> 是 OA 审批通过后的 webhook 入口
///   （<c>[AllowAnonymous]</c> + 签名），不挂用户权限。
/// - <c>webhook</c> 控制器同理走 HMAC。
/// </summary>
public static class HrmPermissions
{
    public const string All = SystemPermissionService.Wildcard;

    public const string HomeView = "hrm:home:view";
    public const string EmployeeView = "hrm:employee:view";
    public const string PayrollView = "hrm:payroll:view";
    public const string LeaveKpiView = "hrm:leave-kpi:view";

    public const string EmployeeManage = "hrm:employee:manage";
    public const string LeaveAdjust = "hrm:leave:adjust";
    public const string KpiManage = "hrm:kpi:manage";
    public const string PayrollManage = "hrm:payroll:manage";

    public static readonly IReadOnlyDictionary<string, string[]> PlatformRoleMap =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            // 现阶段不给 editor：HR/薪酬不是「编辑员」语义能覆盖的
            ["editor"] = [],
            ["common"] = [],
            ["customer"] = [],
            ["supplier"] = [],
        };
}

/// <summary>HRM 权限解析（现阶段只看 UMC 平台角色）。</summary>
public class HrmPermissionService(IHttpContextAccessor http)
    : SystemPermissionService(http)
{
    protected override IReadOnlyDictionary<string, string[]> PlatformRolePermissions
        => HrmPermissions.PlatformRoleMap;

    protected override string[] FallbackPermissions => [];
}
