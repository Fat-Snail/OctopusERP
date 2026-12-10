using System.Security.Claims;

namespace OctopusCommon.Security;

/// <summary>
/// 字段级敏感信息可见性判定（跨系统共用）。
///
/// 与 UMC 的 SensitiveFieldService 使用同一权限码：UMC 在签发 JWT 时把
/// <c>permission</c> claim 带出来，业务系统直接读 claim 即可，无需再回源 UMC。
/// admin 的通配符与 UMC 的 <c>*:*:*</c> 语义保持一致；读不到 claim 时按不可见处理。
/// </summary>
public static class SensitiveFieldPolicy
{
    public const string ViewSensitivePermission = "system:user:sensitive:view";
    public const string Wildcard = "*:*:*";

    public static bool CanViewSensitive(ClaimsPrincipal principal) =>
        principal.HasClaim("permission", Wildcard) ||
        principal.HasClaim("permission", ViewSensitivePermission);
}
