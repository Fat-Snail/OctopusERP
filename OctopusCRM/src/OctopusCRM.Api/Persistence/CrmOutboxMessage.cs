namespace OctopusCRM.Api.Persistence;

/// <summary>CRM 关键业务事件的持久发件箱：先落库、再重试投递，不随请求结束丢失。</summary>
public class CrmOutboxMessage
{
    public long Id { get; set; }
    public string Target { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public string Status { get; set; } = "pending";
    public int Attempts { get; set; }
    public DateTime NextAttemptAtUtc { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
}
