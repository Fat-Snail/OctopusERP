namespace OctopusUMC.Api.DTOs;

/// <summary>审计事件响应（只读）</summary>
public class AuditLogResponse
{
    public long EventId { get; set; }
    public string Tenant { get; set; } = string.Empty;
    public string System { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string Operation { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Params { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string Result { get; set; } = string.Empty;
    public string Changes { get; set; } = string.Empty;
    public int Status { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public long CostMs { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public string UserAgent { get; set; } = string.Empty;
}
