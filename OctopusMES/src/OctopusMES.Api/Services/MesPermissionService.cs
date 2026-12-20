using OctopusCommon.Security;

namespace OctopusMES.Api.Services;

/// <summary>
/// MES 权限码与「角色 → 权限」映射（服务端唯一事实源）。
///
/// 背景：MES 各控制器只有类级 <c>[Authorize]</c>，任何登录员工都能改排产、
/// 派工报工、调整班组、维护供应商与工艺配置、创建采购单。
///
/// 设计取舍（与 WMS/CRM/PLM 一致）：
/// - **读端点保持登录即可**：看板、进度、统计是车间日常。
/// - **车间作业类**（工单/排产/班组/生产订单）给业务岗（UMC <c>editor</c>）。
/// - **配置与资金类**（MES 产品工艺、采购单、供应商主数据）当前仅 admin，
///   等 MES 有本地角色表后再拆「计划员 / 采购 / 工艺员」。
/// - **门户端点不参与**：<c>/api/portal/*</c> 面向供应商令牌（sub→supplier 行级
///   隔离）；<c>webhook</c>、<c>integration/plm</c> 走 HMAC/内部密钥。
/// </summary>
public static class MesPermissions
{
    public const string All = SystemPermissionService.Wildcard;

    // 车间作业（editor）
    public const string WorkOrderManage = "mes:workorder:manage";
    public const string ScheduleManage = "mes:schedule:manage";
    public const string TeamManage = "mes:team:manage";
    public const string ProductionOrderManage = "mes:production-order:manage";
    public const string MrpManage = "mes:mrp:manage";

    // 配置与资金（当前仅 admin）
    public const string ProductManage = "mes:product:manage";
    public const string PurchaseManage = "mes:purchase:manage";
    public const string SupplierManage = "mes:supplier:manage";
    /// <summary>跨系统发件箱管理：查看、人工重发（当前仅 admin）</summary>
    public const string OutboxManage = "mes:outbox:manage";

    // YE-34：盲盒采购询价与来料检验（采购员 / admin）
    public const string RfqManage = "mes:rfq:manage";
    public const string ToolingManage = "mes:tooling:manage";
    public const string IqcManage = "mes:iqc:manage";
    public const string MilestoneManage = "mes:milestone:manage";
    public const string BuyerWorkbenchView = "mes:workbench:buyer";
    public const string McWorkbenchView = "mes:workbench:mc";

    private static readonly string[] ShopFloor =
    [
        WorkOrderManage, ScheduleManage, TeamManage, ProductionOrderManage, MrpManage,
    ];

    /// <summary>采购员（李梅）：询价/模具/来料/里程碑 + 采购单/供应商主数据。</summary>
    private static readonly string[] Buyer =
    [
        RfqManage, ToolingManage, IqcManage, MilestoneManage, PurchaseManage, SupplierManage, BuyerWorkbenchView,
    ];

    /// <summary>物控 MC（黄建伟）：MRP / 生产订单 / 工单 / 排程 + 里程碑跟催。</summary>
    private static readonly string[] MaterialControl =
    [
        MrpManage, ProductionOrderManage, WorkOrderManage, ScheduleManage, MilestoneManage, McWorkbenchView,
    ];

    public static readonly IReadOnlyDictionary<string, string[]> PlatformRoleMap =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["editor"] = ShopFloor,
            ["common"] = [],
            ["customer"] = [],
            ["supplier"] = [],
            ["yiyi_buyer"] = Buyer,
            ["yiyi_mc"] = MaterialControl,
        };
}

/// <summary>MES 权限解析（现阶段只看 UMC 平台角色）。</summary>
public class MesPermissionService(IHttpContextAccessor http)
    : SystemPermissionService(http)
{
    protected override IReadOnlyDictionary<string, string[]> PlatformRolePermissions
        => MesPermissions.PlatformRoleMap;

    // 读端点不加门禁，空集不影响车间日常
    protected override string[] FallbackPermissions => [];
}
