namespace OctopusUMC.Core.Domain.Entities;

/// <summary>
/// 用户类型（ADR-010）：所有能登录的用户都在 sys_user，靠类型区分身份。
///
/// - employee：平台员工，才允许下发 OA 通讯录等下游；
/// - customer：零售域邀请进来的普通客户；
/// - partner：零售域邀约进店的店面会员（店员/收银/店长）。
/// </summary>
public static class UserTypes
{
    public const string Employee = "employee";
    public const string Customer = "customer";
    public const string Partner = "partner";

    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
        { Employee, Customer, Partner };

    /// <summary>零售内部接口允许建的类型：不允许经此通道建 employee（防越权建员工）。</summary>
    public static readonly HashSet<string> RetailAllowed = new(StringComparer.OrdinalIgnoreCase)
        { Customer, Partner };

    public static bool IsValid(string? type) =>
        !string.IsNullOrWhiteSpace(type) && All.Contains(type.Trim());

    public static bool IsRetailAllowed(string? type) =>
        !string.IsNullOrWhiteSpace(type) && RetailAllowed.Contains(type.Trim());

    /// <summary>规范化：非法/空值回退 customer，保证下游永远不会收到脏类型。</summary>
    public static string Normalize(string? type) =>
        IsValid(type) ? type!.Trim().ToLowerInvariant() : Customer;
}
