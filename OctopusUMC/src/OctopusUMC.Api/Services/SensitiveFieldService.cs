using System.Security.Claims;

namespace OctopusUMC.Api.Services;

/// <summary>
/// 字段级权限：敏感字段按 permission claim 决定返回原文还是掩码。
/// 判定入口与 HasPermissionAttribute 保持一致（支持 *:*:* 通配），
/// 既覆盖列表/详情，也覆盖由同一 Mapper 生成的导出内容。
/// </summary>
public sealed class SensitiveFieldService
{
    public const string ViewSensitivePermission = "system:user:sensitive:view";
    public const string Mask = "****";

    public bool CanViewSensitive(ClaimsPrincipal principal) =>
        principal.HasClaim("permission", "*:*:*") ||
        principal.HasClaim("permission", ViewSensitivePermission);

    public string MaskEmail(string? value, ClaimsPrincipal principal)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        if (CanViewSensitive(principal)) return value;

        var at = value.IndexOf('@');
        if (at <= 0) return Mask;
        var local = value[..at];
        var head = local.Length > 1 ? local[..1] : local;
        return $"{head}{Mask}@{value[(at + 1)..]}";
    }

    public string? MaskPhone(string? value, ClaimsPrincipal principal)
    {
        if (string.IsNullOrEmpty(value)) return value;
        if (CanViewSensitive(principal)) return value;
        return value.Length <= 7 ? Mask : $"{value[..3]}{Mask}{value[^4..]}";
    }

    public string? MaskKcSub(string? value, ClaimsPrincipal principal) =>
        string.IsNullOrEmpty(value) || CanViewSensitive(principal) ? value : Mask;
}
