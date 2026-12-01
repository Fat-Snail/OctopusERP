namespace OctopusUMC.Core.Domain.Entities;

/// <summary>
/// FR-09 短信发送记录：每次发送（成功/失败/仿真）都落一条，便于审计与排障。
/// 验证码明文不落库，Content 仅存模板渲染后的通知文本；验证码本身放分布式缓存。
/// </summary>
public class SmsSendRecord
{
    public long RecordId { get; set; }
    /// <summary>手机号（脱敏后存储由服务层负责）</summary>
    public string Phone { get; set; } = string.Empty;
    /// <summary>业务类型：login_code / reset_password / approval_notify / alert</summary>
    public string BizType { get; set; } = string.Empty;
    /// <summary>短信内容（验证码场景只写"验证码已发送"，不含明文）</summary>
    public string Content { get; set; } = string.Empty;
    /// <summary>provider 标识：simulated / aliyun / tencent</summary>
    public string Provider { get; set; } = "simulated";
    /// <summary>1=成功 0=失败</summary>
    public int Status { get; set; }
    public string? ErrorMsg { get; set; }
    public DateTime SentAt { get; set; }
}
