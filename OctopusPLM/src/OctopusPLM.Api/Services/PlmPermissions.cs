using OctopusCommon.Security;

namespace OctopusPLM.Api.Services;

/// <summary>
/// PLM 权限码。命名与其它子系统一致：<c>plm:{模块}:{动作}</c>。
///
/// 背景：PLM 早先用「命名策略 + <c>RequireRole</c>」做 RBAC（<c>ProductManage</c> 等），
/// 能挡住越权写操作，但前端拿不到「我能干什么」——只能靠猜角色名，于是按钮
/// 要么全显示（点了才 403），要么按角色名硬编码（和策略表漂移）。
///
/// 本文件把「策略 → 权限码 → 所需平台角色」收成**一张表**：
/// <c>Program.cs</c> 注册策略、<see cref="PlmPermissionService"/> 出权限清单，
/// 两边都从 <see cref="PlmPolicies.Rules"/> 派生，不可能各说各话。
/// </summary>
public static class PlmPermissions
{
    public const string MaterialManage = "plm:material:manage";
    public const string BomTemplateManage = "plm:bom-template:manage";
    public const string BomTemplateApply = "plm:bom-template:apply";
    public const string BomTemplateExtract = "plm:bom-template:extract";
    public const string ProductManage = "plm:product:manage";
    public const string ProductReview = "plm:product:review";
    public const string CategoryManage = "plm:category:manage";
    public const string ChannelManage = "plm:channel:manage";

    /// <summary>向量模型下载/重建：运维动作，仅 admin。</summary>
    public const string VectorAdmin = "plm:vector:admin";
}

/// <summary>一条策略规则：策略名、对应权限码、允许的平台角色。</summary>
public sealed record PlmPolicyRule(string Policy, string Capability, string[] Roles);

public static class PlmPolicies
{
    /// <summary>
    /// 唯一事实源。加一条写权限 = 在这里加一行，策略与 my-perms 同时生效。
    /// </summary>
    public static readonly PlmPolicyRule[] Rules =
    [
        new("MaterialManage", PlmPermissions.MaterialManage, ["admin", "editor"]),
        new("BomTemplateManage", PlmPermissions.BomTemplateManage, ["admin", "editor"]),
        new("BomTemplateApply", PlmPermissions.BomTemplateApply, ["admin", "editor"]),
        new("BomTemplateExtract", PlmPermissions.BomTemplateExtract, ["admin", "editor"]),
        new("ProductManage", PlmPermissions.ProductManage, ["admin", "editor"]),
        new("ProductReview", PlmPermissions.ProductReview, ["admin", "editor"]),
        new("CategoryManage", PlmPermissions.CategoryManage, ["admin", "editor"]),
        new("ChannelManage", PlmPermissions.ChannelManage, ["admin", "editor"]),
        new("VectorAdmin", PlmPermissions.VectorAdmin, ["admin"]),
    ];

    /// <summary>
    /// 平台角色 → 权限码。admin 由共享底座直接给通配 <c>*</c>，这里不必枚举；
    /// 但仍显式列出 editor/common，方便一眼看出「业务岗能做什么」。
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> PlatformRoleMap =
        BuildRoleMap();

    private static IReadOnlyDictionary<string, string[]> BuildRoleMap()
    {
        var map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["editor"] = Rules.Where(r => r.Roles.Contains("editor"))
                               .Select(r => r.Capability).ToArray(),
            ["common"] = [],
        };
        // admin 走通配；把规则里显式允许 admin 的码也挂上，便于不经通配的调用方
        map["admin"] = Rules.Where(r => r.Roles.Contains("admin"))
                            .Select(r => r.Capability).ToArray();
        return map;
    }
}

/// <summary>PLM 权限解析（现阶段只看 UMC 平台角色）。</summary>
public class PlmPermissionService(IHttpContextAccessor http)
    : SystemPermissionService(http)
{
    protected override IReadOnlyDictionary<string, string[]> PlatformRolePermissions
        => PlmPolicies.PlatformRoleMap;

    // 读端点不加门禁（商品/类目/物料查看是日常动作），空集不会锁死业务
    protected override string[] FallbackPermissions => [];
}
