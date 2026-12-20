namespace OctopusOA.Api.Persistence;

/// <summary>OA 关键跨系统事件的持久发件箱；失败可重试，不静默丢弃业务回调。</summary>
public class OaOutboxMessage
{
    public long Id { get; set; }
    public string Target { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    /// <summary>pending / delivered / dead</summary>
    public string Status { get; set; } = "pending";
    public int Attempts { get; set; }
    public DateTime NextAttemptAtUtc { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
}
