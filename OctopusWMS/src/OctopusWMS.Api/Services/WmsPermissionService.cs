using OctopusCommon.Security;
using OctopusCommon.Seeding;

namespace OctopusWMS.Api.Services;

/// <summary>
/// WMS 权限码与「角色 → 权限」映射（服务端唯一事实源）。
///
/// 背景：WMS 的 36 个控制器全部只有类级 <c>[Authorize]</c>，任何登录员工都能
/// 调整/冻结库存、建出库单、发起头程发运、改仓库主数据、做报关与税费、
/// 配计费规则、甚至改「数据范围」本身。仓储是资金与实物的交叉点，必须分层。
///
/// 设计取舍（与 PLM/OA/FIN 一致）：
/// - **读端点不加权限**：仓内作业、看板、台账查询对全员开放，避免加固把日常
///   业务打断（PLM 加固时也是同样口径：reads stay open）。
/// - **写端点按模块收紧**：一个模块一个 manage 码，便于后续拆细。
/// - <c>admin</c> 通配；<c>editor</c> 视为「仓库作业岗」，可做实物作业，
///   但不能动主数据/报关/计费/稽核/数据范围这类配置与管理动作；
///   <c>common</c> 因此只剩只读。
/// - 内部通道（<c>/api/inventory/internal/*</c>、<c>webhook</c>、HMAC 端点）
///   走 <c>X-Internal-Secret</c>/签名，不挂用户权限。
/// - 将来要区分「仓库主管 / 关务 / 结算」时，覆写
///   <see cref="SystemPermissionService.GetLocalRolesAsync"/> 接本地角色表即可。
/// </summary>
public static class WmsPermissions
{
    public const string All = SystemPermissionService.Wildcard;

    // ── 实物作业（editor 可做）────────────────────────────
    public const string InventoryAdjust = "wms:inventory:adjust";
    public const string InboundManage = "wms:inbound:manage";
    public const string OutboundManage = "wms:outbound:manage";
    public const string StocktakeManage = "wms:stocktake:manage";
    public const string MovementManage = "wms:movement:manage";
    public const string QcManage = "wms:qc:manage";
    public const string RmaManage = "wms:rma:manage";
    public const string ReplenishmentManage = "wms:replenishment:manage";
    public const string DocumentsManage = "wms:documents:manage";
    public const string TrackingManage = "wms:tracking:manage";
    public const string FulfillmentManage = "wms:fulfillment:manage";
    public const string MeasurementManage = "wms:measurement:manage";
    public const string SerialManage = "wms:serial:manage";
    /// <summary>YE-35 生产仓作业：上架/齐套发料/线边补料/退料余料/循环盘点。</summary>
    public const string ProductionManage = "wms:production:manage";

    // ── 配置与管理（当前仅 admin）─────────────────────────
    public const string MasterManage = "wms:master:manage";
    public const string CustomsManage = "wms:customs:manage";
    public const string BillingManage = "wms:billing:manage";
    public const string AuditManage = "wms:audit:manage";
    public const string ScopeManage = "wms:scope:manage";

    /// <summary>仓库作业岗（UMC editor）</summary>
    private static readonly string[] Operator =
    [
        InventoryAdjust, InboundManage, OutboundManage, StocktakeManage, MovementManage,
        QcManage, RmaManage, ReplenishmentManage, DocumentsManage, TrackingManage,
        FulfillmentManage, MeasurementManage, SerialManage, ProductionManage,
    ];

    /// <summary>平台角色（UMC JWT role）→ 权限集合</summary>
    public static readonly IReadOnlyDictionary<string, string[]> PlatformRoleMap =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["editor"] = Operator,
            // YE-35 仓库主管蔡明（yiyi_warehouse）：与仓库作业岗同权限集，可做生产仓全部实物作业。
            [DemoCompanyProfile.YiYouWarehouseRoleKey] = Operator,
            // common 不写权限码：读端点本来就对登录用户开放，写端点一律拒绝
            ["common"] = [],
            ["customer"] = [],
            ["supplier"] = [],
        };
}

/// <summary>WMS 权限解析（现阶段只看 UMC 平台角色）。</summary>
public class WmsPermissionService(IHttpContextAccessor http)
    : SystemPermissionService(http)
{
    protected override IReadOnlyDictionary<string, string[]> PlatformRolePermissions
        => WmsPermissions.PlatformRoleMap;

    // 读端点不加门禁，因此空集不会锁死任何人：普通员工仍能查库存、看台账
    protected override string[] FallbackPermissions => [];
}
