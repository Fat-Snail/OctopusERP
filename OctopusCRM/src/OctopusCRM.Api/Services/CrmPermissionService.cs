using OctopusCommon.Security;

namespace OctopusCRM.Api.Services;

/// <summary>
/// CRM 权限码与「角色 → 权限」映射（服务端唯一事实源）。
///
/// 背景：CRM 的 Customer/Contract/Quote/Inquiry 四个控制器只有类级
/// <c>[Authorize]</c>，任何登录员工都能新建/删除客户档案、改合同、终止合同、
/// 登记并确认收款——后者会经 webhook 直接生成 FIN 凭证，属于资金事实。
///
/// 设计取舍（与 WMS/PLM/FIN 一致）：
/// - **读端点保持登录即可**：销售看客户、看报价、看板是日常动作，收紧会打断业务。
/// - **客户/询盘/报价/合同生命周期**给业务岗（UMC <c>editor</c>）。
/// - **收款登记与确认**（<c>crm:payment:manage</c>）单独一档，当前仅 admin：
///   它会驱动财务凭证，等 CRM 有本地角色表后再拆给「财务确认」岗。
/// - **门户端点不参与**：<c>/api/portal/*</c> 面向 customer/supplier 令牌，
///   走自己的行级隔离；<c>webhook</c>、<c>approval-callback</c>、
///   <c>product-stats</c>、<c>user-sync</c> 是 HMAC/内部通道，不挂用户权限。
/// </summary>
public static class CrmPermissions
{
    public const string All = SystemPermissionService.Wildcard;

    public const string CustomerManage = "crm:customer:manage";
    public const string LeadManage = "crm:lead:manage";
    public const string InquiryManage = "crm:inquiry:manage";
    public const string QuoteManage = "crm:quote:manage";
    public const string ContractManage = "crm:contract:manage";
    public const string PaymentManage = "crm:payment:manage";
    public const string CreditManage = "crm:credit:manage";
    /// <summary>跨系统发件箱管理：查看、人工重发失败/死信消息（当前仅 admin）</summary>
    public const string OutboxManage = "crm:outbox:manage";

    /// <summary>业务岗（UMC editor）：可推进商机与合同，不可确认收款</summary>
    private static readonly string[] Sales =
    [
        CustomerManage, LeadManage, InquiryManage, QuoteManage, ContractManage,
    ];

    public static readonly IReadOnlyDictionary<string, string[]> PlatformRoleMap =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["editor"] = Sales,
            ["common"] = [],
            ["customer"] = [],
            ["supplier"] = [],
        };
}

/// <summary>CRM 权限解析（现阶段只看 UMC 平台角色）。</summary>
public class CrmPermissionService(IHttpContextAccessor http)
    : SystemPermissionService(http)
{
    protected override IReadOnlyDictionary<string, string[]> PlatformRolePermissions
        => CrmPermissions.PlatformRoleMap;

    // 读端点不加门禁，空集不会锁死销售日常
    protected override string[] FallbackPermissions => [];
}
