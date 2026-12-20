namespace OctopusMES.Api.Persistence;

/// <summary>MES 关键业务事件（如工单完工入库）的持久发件箱。</summary>
public class MesOutboxMessage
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
