namespace OctopusUMC.Api.DTOs;

/// <summary>登录请求</summary>
public class LoginRequest
{
    /// <summary>用户名</summary>
    public string UserName { get; set; } = string.Empty;
    /// <summary>密码（明文）</summary>
    public string Password { get; set; } = string.Empty;
    /// <summary>记住我</summary>
    public bool RememberMe { get; set; }
}

/// <summary>登录响应</summary>
public class LoginResponse
{
    /// <summary>用户ID</summary>
    public long UserId { get; set; }
    /// <summary>用户名</summary>
    public string UserName { get; set; } = string.Empty;
    /// <summary>昵称</summary>
    public string NickName { get; set; } = string.Empty;
    /// <summary>头像URL</summary>
    public string? Avatar { get; set; }
    /// <summary>邮箱</summary>
    public string? Email { get; set; }
    /// <summary>手机号</summary>
    public string? PhoneNumber { get; set; }
    /// <summary>性别</summary>
    public string? Sex { get; set; }
    /// <summary>角色标识列表</summary>
    public List<string> Roles { get; set; } = new();
    /// <summary>权限标识列表</summary>
    public List<string> Permissions { get; set; } = new();
    /// <summary>当前租户/公司（由部门树根节点解析，不伪造）</summary>
    public string? Tenant { get; set; }
    public long? TenantId { get; set; }
    public string? Dept { get; set; }
    public string? ScopeLabel { get; set; }
}

/// <summary>用户自助重置密码请求（凭邮件 token）</summary>
public class SelfResetPasswordRequest
{
    /// <summary>邮件链接中的重置 token</summary>
    public string Token { get; set; } = string.Empty;
    /// <summary>新密码</summary>
    public string NewPassword { get; set; } = string.Empty;
}

/// <summary>用户自助修改资料请求（只允许改本人昵称/手机/邮箱/性别/头像）</summary>
public class UpdateProfileRequest
{
    /// <summary>昵称（必填）</summary>
    public string NickName { get; set; } = string.Empty;
    /// <summary>手机号（不传则不改）</summary>
    public string? PhoneNumber { get; set; }
    /// <summary>邮箱（不传则不改）</summary>
    public string? Email { get; set; }
    /// <summary>性别（不传则不改：0 女 / 1 男 / 2 未知）</summary>
    public string? Sex { get; set; }
    /// <summary>头像URL（不传则不改）</summary>
    public string? Avatar { get; set; }
}

/// <summary>用户自助修改密码请求（校验旧密码）</summary>
public class ChangePasswordRequest
{
    /// <summary>当前密码（明文）</summary>
    public string OldPassword { get; set; } = string.Empty;
    /// <summary>新密码（明文，至少 8 位）</summary>
    public string NewPassword { get; set; } = string.Empty;
}
