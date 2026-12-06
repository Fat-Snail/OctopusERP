namespace OctopusUMC.Api.DTOs;

/// <summary>内部批量用户查询请求（只按 ID 查，上限 200，与 PLM batch 对齐）。</summary>
public sealed class InternalUserBatchRequest
{
    public List<long>? UserIds { get; set; }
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
