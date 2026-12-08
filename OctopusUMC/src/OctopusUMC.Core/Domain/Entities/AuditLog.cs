namespace OctopusUMC.Core.Domain.Entities;

/// <summary>
/// 统一审计事件（追加写，不允许更新/删除）。
/// 字段与网关 OctopusGateway.Api.Services.AuditEvent 对齐，并额外保留请求体、IP、UA 与数据变更快照。
/// 与 sys_oper_log 的区别：后者是运维友好的「操作日志」，可被管理员清理；
/// 本表是合规意义上的审计流水，只在应用层暴露 Append / Query。
/// </summary>
public class AuditLog
{
    public long EventId { get; set; }

    /// <summary>租户标识（X-Tenant-Id）</summary>
    public string Tenant { get; set; } = string.Empty;

    /// <summary>来源系统，固定为 umc</summary>
    public string System { get; set; } = "umc";

    /// <summary>操作者用户 ID；匿名请求记为 anonymous</summary>
    public string UserId { get; set; } = "anonymous";

    /// <summary>业务操作名，优先取 [Log] 标题，否则 Controller.Action</summary>
    public string Operation { get; set; } = string.Empty;

    public string Method { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;

    /// <summary>已脱敏的 query string</summary>
    public string Params { get; set; } = string.Empty;

    /// <summary>已脱敏的请求体（截断保存）</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>响应状态码</summary>
    public string Result { get; set; } = string.Empty;

    /// <summary>实体变更前后快照（JSON 数组）</summary>
    public string Changes { get; set; } = string.Empty;

    /// <summary>1 = 成功，0 = 失败（与网关审计一致）</summary>
    public int Status { get; set; }

    public string? Error { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
    public long CostMs { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public string UserAgent { get; set; } = string.Empty;
}
