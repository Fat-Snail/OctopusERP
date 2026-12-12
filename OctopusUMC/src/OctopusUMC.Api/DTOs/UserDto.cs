namespace OctopusUMC.Api.DTOs;

/// <summary>用户信息响应</summary>
public class UserResponse
{
    public long UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string NickName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string Sex { get; set; } = "0";
    public string? Avatar { get; set; }
    public int Status { get; set; }
    public long DeptId { get; set; }
    public string DeptName { get; set; } = string.Empty;
    public long? PostId { get; set; }
    public string? PostName { get; set; }
    public List<long> DeptIds { get; set; } = new();
    public List<long> PostIds { get; set; } = new();
    public List<string> Roles { get; set; } = new();
    public DateTime CreateTime { get; set; }
    public string? Remark { get; set; }

    /// <summary>employee | customer | partner（ADR-010）</summary>
    public string UserType { get; set; } = "employee";

    /// <summary>umc | retail</summary>
    public string Source { get; set; } = "umc";

    /// <summary>对应 Keycloak 用户 id</summary>
    public string? KcSub { get; set; }
}

/// <summary>创建用户请求</summary>
public class CreateUserRequest
{
    public string UserName { get; set; } = string.Empty;
    public string NickName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string Sex { get; set; } = "0";
    public string Password { get; set; } = string.Empty;
    public List<long> DeptIds { get; set; } = new();
    public List<long> PostIds { get; set; } = new();
    public List<long> RoleIds { get; set; } = new();
    public int Status { get; set; } = 1;
    public string? Remark { get; set; }
}

/// <summary>修改用户请求</summary>
public class UpdateUserRequest
{
    public long UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string NickName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string Sex { get; set; } = "0";
    public List<long> DeptIds { get; set; } = new();
    public List<long> PostIds { get; set; } = new();
    public List<long> RoleIds { get; set; } = new();
    public int Status { get; set; } = 1;
    public string? Remark { get; set; }

    /// <summary>
    /// 用户类型：employee | customer | partner。
    /// 空值表示不修改（兼容旧前端）；非法值直接拒绝，不写脏数据。
    /// </summary>
    public string? UserType { get; set; }
}

/// <summary>重置密码请求</summary>
public class ResetPasswordRequest
{
    public long UserId { get; set; }
    public string NewPassword { get; set; } = string.Empty;
}

/// <summary>更新用户状态请求</summary>
public class UpdateStatusRequest
{
    public long UserId { get; set; }
    public int Status { get; set; }
}

/// <summary>内部接口：零售域建号（ADR-010）</summary>
public class InternalCreateUserRequest
{
    public string UserName { get; set; } = string.Empty;
    public string? NickName { get; set; }
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string Password { get; set; } = string.Empty;
    /// <summary>默认 retail</summary>
    public string? Source { get; set; }

    /// <summary>
    /// 用户类型：customer（普通客户）| partner（邀约店面会员）。
    /// 默认 partner——零售域所有建号都是邀约入店，即店面会员；
    /// 不允许经此接口建 employee（员工只能由 UMC 管理端创建）。
    /// </summary>
    public string? UserType { get; set; }
}

/// <summary>内部接口：接管已在 Keycloak 存在的存量用户</summary>
public class InternalAdoptUserRequest
{
    public string UserName { get; set; } = string.Empty;
    public string KcSub { get; set; } = string.Empty;
    public string? NickName { get; set; }
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string? UserType { get; set; }
    public string? Source { get; set; }
    public int Status { get; set; } = 1;
}
