namespace OctopusUMC.Api.Services;

/// <summary>FR-09 短信通道抽象：仿真 / 阿里云 / 腾讯云实现同一契约。</summary>
public interface ISmsProvider
{
    string ProviderCode { get; }
    Task<SmsSendResult> SendAsync(string phone, string content, CancellationToken ct = default);
}

public sealed record SmsSendResult(bool Success, string? Error = null);

/// <summary>
/// 短信配置。无凭证（AccessKeyId 为空）时自动进入仿真模式，与淘宝 adapter 策略一致。
/// </summary>
public class SmsSettings
{
    /// <summary>simulated / aliyun / tencent；凭证缺失时强制 simulated</summary>
    public string Provider { get; set; } = "simulated";
    public string AccessKeyId { get; set; } = string.Empty;
    public string AccessKeySecret { get; set; } = string.Empty;
    public string SignName { get; set; } = "OctopusERP";
    /// <summary>验证码模板 ID（云厂商模板）</summary>
    public string TemplateCode { get; set; } = string.Empty;
    /// <summary>验证码有效期（分钟）</summary>
    public int CodeTtlMinutes { get; set; } = 5;
    public bool IsSimulated =>
        Provider.Equals("simulated", StringComparison.OrdinalIgnoreCase) ||
        string.IsNullOrWhiteSpace(AccessKeyId) || string.IsNullOrWhiteSpace(AccessKeySecret);
}
