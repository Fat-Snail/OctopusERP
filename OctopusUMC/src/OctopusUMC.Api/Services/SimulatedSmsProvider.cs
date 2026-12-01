using Microsoft.Extensions.Options;

namespace OctopusUMC.Api.Services;

/// <summary>
/// FR-09 仿真短信通道：无外部凭证时默认启用，发送恒定成功并把内容写入日志，
/// 便于本地/CI 验证全链路（验证码生成 → 发送 → 落库 → 校验）。
/// </summary>
public sealed class SimulatedSmsProvider(ILogger<SimulatedSmsProvider> logger)
    : ISmsProvider
{
    public string ProviderCode => "simulated";

    public Task<SmsSendResult> SendAsync(string phone, string content, CancellationToken ct = default)
    {
        logger.LogInformation("[sms:simulated] to={Phone} content={Content}", Mask(phone), content);
        return Task.FromResult(new SmsSendResult(true));
    }

    /// <summary>手机号脱敏：138****0001</summary>
    public static string Mask(string phone) =>
        string.IsNullOrEmpty(phone) || phone.Length < 7
            ? phone
            : $"{phone[..3]}****{phone[^4..]}";
}

/// <summary>
/// FR-09 云厂商短信通道框架：凭证到位后在此接入阿里云/腾讯云 SDK。
/// 当前未注入 SDK 依赖，保留 hook 与明确错误，避免误配时静默丢消息。
/// </summary>
public sealed class CloudSmsProvider(IOptions<SmsSettings> options, ILogger<CloudSmsProvider> logger)
    : ISmsProvider
{
    private readonly SmsSettings _cfg = options.Value;

    public string ProviderCode => _cfg.Provider.ToLowerInvariant();

    public Task<SmsSendResult> SendAsync(string phone, string content, CancellationToken ct = default)
    {
        // TODO(凭证到位后)：按 _cfg.Provider 调用阿里云 Dysmsapi / 腾讯云 sms.v20210111 SDK，
        // 使用 _cfg.SignName / _cfg.TemplateCode 下发；失败时返回 SmsSendResult(false, error)。
        logger.LogWarning("[sms:{Provider}] 真实通道尚未接入 SDK，短信未下发 to={Phone}", ProviderCode,
            SimulatedSmsProvider.Mask(phone));
        return Task.FromResult(new SmsSendResult(false, $"{ProviderCode} SDK 尚未接入"));
    }
}
