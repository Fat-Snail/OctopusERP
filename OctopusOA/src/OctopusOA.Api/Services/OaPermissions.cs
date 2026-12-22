namespace OctopusOA.Api.Services;

/// <summary>
/// OA 权限码与「角色 → 权限」映射（服务端唯一事实源）。
///
/// 背景：OA 此前只有类级 <c>[Authorize]</c>，任何登录员工都能调用流程设计器、
/// 审批模板、员工档案、考勤规则、会议室、甚至「修改他人 OA 角色」——
/// 后者等于自助提权。前端虽然用 <c>isAdmin</c> 藏了菜单，但藏不等于拦。
///
/// 设计取舍：
/// - 权限码放在 OA 本地而不是 UMC 菜单表：UMC 的 <c>sys_menu</c> 里没有任何 <c>oa:</c> 前缀，
///   把每个子系统的功能权限都塞进 UMC 会让那张表变成跨系统大杂烩，且各系统发布节奏不同。
///   UMC 继续负责「身份 + 平台角色」，业务权限由各系统自己声明。
/// - 日常操作（发起/审批自己的待办/打卡/订会议室）必须留给普通员工，
///   否则等于把 OA 锁死；只有「管理类」才收紧。
/// </summary>
public static class OaPermissions
{
    /// <summary>超级权限通配（管理员）</summary>
    public const string All = "*";

    // ── 日常使用类（所有员工）──────────────────────────────
    /// <summary>发起申请、处理自己的待办、查看我的申请</summary>
    public const string RequestUse = "oa:request:use";
    /// <summary>考勤打卡 / 查看自己的考勤</summary>
    public const string AttendanceCheck = "oa:attendance:check";
    /// <summary>预订/取消自己的会议</summary>
    public const string MeetingBook = "oa:meeting:book";

    // ── 管理类 ────────────────────────────────────────
    /// <summary>审批模板维护（新增/修改/删除/节点）</summary>
    public const string TemplateEdit = "oa:template:edit";
    /// <summary>流程定义设计（保存/发布流程）</summary>
    public const string FlowDesign = "oa:flow:design";
    /// <summary>员工档案维护（新增/修改/离职/删除）</summary>
    public const string EmployeeManage = "oa:employee:manage";
    /// <summary>员工档案查看（HR 花名册，普通员工不应拉全员名单）</summary>
    public const string EmployeeRead = "oa:employee:read";
    /// <summary>员工入职确认/驳回（部门主管或 HR 管理员）</summary>
    public const string EmployeeReview = "oa:employee:review";
    /// <summary>会议室维护</summary>
    public const string MeetingRoomManage = "oa:meeting:room";
    /// <summary>考勤规则/班次维护</summary>
    public const string AttendanceRuleManage = "oa:attendance:rule";
    /// <summary>OA 角色分配（唯一能改他人角色的权限，越权风险最高）</summary>
    public const string OaRoleAssign = "oa:user:role";
    /// <summary>查看全部审批单（不限本人相关）</summary>
    public const string ApprovalViewAll = "oa:approval:all";
    /// <summary>考勤统计/异常查看（管理视角）</summary>
    public const string AttendanceStats = "oa:attendance:stats";
    /// <summary>跨系统发件箱管理：查看、人工重发失败/死信消息</summary>
    public const string OutboxManage = "oa:outbox:manage";

    /// <summary>OA 角色 → 权限集合</summary>
    public static readonly IReadOnlyDictionary<string, string[]> RolePermissions =
        new Dictionary<string, string[]>
        {
            // 管理员：全量
            ["oa_admin"] = [All],

            // 易尤集团 OA 管理员：与章鱼科技 oa_admin 隔离，避免 RoleStrategy/DeptLeaderStrategy
            // 按 oa_admin 解析审批人时把易尤管理员混进既有演示流程的审批链。
            ["yiyi_oa_admin"] = [All],

            // 易尤集团普通员工：与章鱼科技 oa_user 隔离，避免按 oa_user 会签时
            // 把易尤人员算进既有演示流程的审批票（既有测试契约：oa_user 仅张三+李四）。
            ["yiyi_oa_user"] = [RequestUse, AttendanceCheck, MeetingBook],

            // 部门主管：日常 + 下属入职确认 + 花名册查看（不含模板/流程/角色等系统配置）
            ["oa_manager"] = [RequestUse, AttendanceCheck, MeetingBook, EmployeeReview, EmployeeRead, AttendanceStats],

            // 普通员工：仅日常使用
            ["oa_user"] = [RequestUse, AttendanceCheck, MeetingBook],
        };

    /// <summary>
    /// 纯函数：由「平台角色(UMC JWT role) + OA 角色」推导权限集合。
    /// 单独抽出来是为了能被单元测试直接覆盖，不必起 HTTP。
    /// </summary>
    /// <param name="platformRoles">UMC token 里的 role claim（admin/common/editor…）</param>
    /// <param name="oaRoles">OA 本地 SyncUser.OaRoles</param>
    public static HashSet<string> Resolve(
        IEnumerable<string?>? platformRoles,
        IEnumerable<string?>? oaRoles)
    {
        var perms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 引导态：UMC 超管在 OA 里可能还没有 SyncUser 记录，先按管理员放行，
        // 否则「第一个能进 OA 后台的人」永远进不去，角色也没法分配。
        if (platformRoles?.Contains("admin", StringComparer.OrdinalIgnoreCase) == true)
        {
            perms.Add(All);
            return perms;
        }

        var hasKnownOaRole = false;
        foreach (var role in oaRoles ?? [])
        {
            if (string.IsNullOrWhiteSpace(role)) continue;
            if (!RolePermissions.TryGetValue(role, out var mapped)) continue;
            hasKnownOaRole = true;
            foreach (var p in mapped) perms.Add(p);
        }

        // 兜底：没有可识别的 OA 角色时，只给最小可用权限（能正常办公，不能改配置）。
        // 这里刻意不是「空集」——空集会让全员无法发起审批，属于过度收紧引发的可用性事故。
        if (!hasKnownOaRole)
        {
            perms.Add(RequestUse);
            perms.Add(AttendanceCheck);
            perms.Add(MeetingBook);
        }

        return perms;
    }

    /// <summary>权限判定（含通配）</summary>
    public static bool Allows(HashSet<string> perms, string permission) =>
        perms.Contains(All) || perms.Contains(permission);
}
