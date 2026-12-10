namespace OctopusUMC.Api.DTOs;

/// <summary>内部批量用户查询请求（只按 ID 查，上限 200，与 PLM batch 对齐）。</summary>
public sealed class InternalUserBatchRequest
{
    public List<long>? UserIds { get; set; }
}

/// <summary>内部权限策略查询请求：传真实终端用户 ID，而非服务账号。</summary>
public sealed class InternalEffectivePolicyRequest
{
    public long UserId { get; set; }
}

/// <summary>
/// 内部权限策略：让下游系统直接消费 UMC 的行级范围与字段级权限，
/// 不再各自用本地配置推断「当前用户能看到什么」。
/// </summary>
public sealed class InternalEffectivePolicyDto
{
    public long UserId { get; set; }
    public int Scope { get; set; }
    public bool All { get; set; }
    public bool OnlySelf { get; set; }
    public List<long> DeptIds { get; set; } = new();
    public bool CanViewSensitive { get; set; }
    public string FieldsMode => CanViewSensitive ? "full" : "masked";
}

/// <summary>
/// 内部批量用户查询响应：只含展示所需字段。
/// 绝不返回 PasswordHash / KcSub / Email / PhoneNumber 等敏感数据。
/// </summary>
public sealed class InternalUserDto
{
    public long UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string NickName { get; set; } = string.Empty;
    public long? DeptId { get; set; }
    public string? DeptName { get; set; }
    public int Status { get; set; }
    public string UserType { get; set; } = string.Empty;
}
