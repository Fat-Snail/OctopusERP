using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Services;

/// <summary>
/// FR-09 短信服务：统一验证码生成/校验、provider 选择、发送记录落库。
/// 验证码明文只进分布式缓存（键 umc:sms:code:{biz}:{phone}），不落库。
/// </summary>
public class SmsService(
    IDistributedCache cache,
    ApplicationDbContext db,
    IEnumerable<ISmsProvider> providers,
    IOptions<SmsSettings> options,
    ILogger<SmsService> logger)
{
    private readonly SmsSettings _cfg = options.Value;

    public string ActiveProvider => _cfg.IsSimulated ? "simulated" : _cfg.Provider.ToLowerInvariant();

    /// <summary>生成并发送验证码。返回是否成功；验证码本身仅存缓存。</summary>
    public async Task<SmsSendResult> SendCodeAsync(string phone, string bizType, CancellationToken ct = default)
    {
        var code = GenerateCode(phone, bizType);
        var content = $"您的验证码是 {code}，{_cfg.CodeTtlMinutes} 分钟内有效。";
        var result = await DispatchAsync(phone, content, bizType, logContent: $"{bizType} 验证码已发送", ct);
        if (result.Success)
        {
            await cache.SetStringAsync(CacheKey(bizType, phone), code,
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(_cfg.CodeTtlMinutes) }, ct);
        }
        return result;
    }

    /// <summary>读取当前有效验证码（仅仿真模式，供无凭证环境端到端验证；真实通道永不调用）。</summary>
    public async Task<string?> PeekCode(string phone, string bizType, CancellationToken ct = default) =>
        ActiveProvider == "simulated" ? await cache.GetStringAsync(CacheKey(bizType, phone), ct) : null;

    /// <summary>校验验证码（校验后即失效，防重放）。</summary>
    public async Task<bool> VerifyCodeAsync(string phone, string bizType, string code, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code)) return false;
        var key = CacheKey(bizType, phone);
        var cached = await cache.GetStringAsync(key, ct);
        if (!string.Equals(cached, code, StringComparison.Ordinal)) return false;
        await cache.RemoveAsync(key, ct);
        return true;
    }

    /// <summary>发送通知类短信（审批/告警），内容由调用方给出。</summary>
    public Task<SmsSendResult> SendNotificationAsync(string phone, string bizType, string content, CancellationToken ct = default) =>
        DispatchAsync(phone, content, bizType, logContent: content, ct);

    /// <summary>查询发送记录（管理端/排障用）。</summary>
    public async Task<List<SmsSendRecord>> GetRecordsAsync(string? phone, string? bizType, int take = 200)
    {
        return await db.SmsSendRecords
            .Where(r => (string.IsNullOrEmpty(phone) || r.Phone == phone)
                     && (string.IsNullOrEmpty(bizType) || r.BizType == bizType))
            .OrderByDescending(r => r.SentAt)
            .Take(Math.Clamp(take, 1, 1000))
            .ToListAsync();
    }

    private async Task<SmsSendResult> DispatchAsync(string phone, string content, string bizType, string logContent, CancellationToken ct)
    {
        var provider = ResolveProvider();
        SmsSendResult result;
        try
        {
            result = await provider.SendAsync(phone, content, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[sms] 发送异常 provider={Provider} to={Phone}", provider.ProviderCode,
                SimulatedSmsProvider.Mask(phone));
            result = new SmsSendResult(false, ex.Message);
        }

        db.SmsSendRecords.Add(new SmsSendRecord
        {
            Phone = SimulatedSmsProvider.Mask(phone),
            BizType = bizType,
            Content = logContent,
            Provider = provider.ProviderCode,
            Status = result.Success ? 1 : 0,
            ErrorMsg = result.Error,
            SentAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        return result;
    }

    private ISmsProvider ResolveProvider()
    {
        var code = ActiveProvider;
        return providers.FirstOrDefault(p => p.ProviderCode.Equals(code, StringComparison.OrdinalIgnoreCase))
               ?? providers.FirstOrDefault(p => p.ProviderCode == "simulated")
               ?? throw new InvalidOperationException("未注册任何短信通道 provider");
    }

    /// <summary>确定性验证码：仿真模式下按手机号 + 业务 + 日期派生，便于测试与人工验证。</summary>
    private string GenerateCode(string phone, string bizType)
    {
        var material = $"{phone}|{bizType}|{DateTime.UtcNow:yyyyMMddHHmm}";
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(material));
        return (BitConverter.ToUInt32(hash, 0) % 900000 + 100000).ToString();
    }

    private static string CacheKey(string bizType, string phone) => $"umc:sms:code:{bizType}:{phone}";
}
