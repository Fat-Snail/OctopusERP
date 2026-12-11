using Microsoft.Extensions.Options;

namespace OctopusWMS.Api.CrossBorder;

/// <summary>
/// FIX-04：live 模式启动时强制校验三个端点的凭证完整性。
/// simulated 模式直接放行（保证默认演示/test 环境零配置可用）。
/// 校验失败时 OptionsValidationException 会在启动阶段抛出——fail-fast，绝不静默回退 simulated。
/// 仅返回缺失项名称，不返回、不记录任何凭证值。
/// </summary>
public sealed class LiveCredentialValidator : IValidateOptions<CrossBorderOptions>
{
    public ValidateOptionsResult Validate(string? name, CrossBorderOptions o)
    {
        if (!o.IsLive) return ValidateOptionsResult.Success;

        var missing = new List<string>();
        Collect("Channel", o.Live.Channel, missing);
        Collect("Shipping", o.Live.Shipping, missing);
        Collect("Customs", o.Live.Customs, missing);

        return missing.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(missing);
    }

    private static void Collect(string group, LiveEndpointOptions ep, List<string> missing)
    {
        if (string.IsNullOrWhiteSpace(ep.Endpoint)) missing.Add($"{group}.Endpoint");
        if (string.IsNullOrWhiteSpace(ep.ApiKey)) missing.Add($"{group}.ApiKey");
        var signer = ep.Signer?.Trim().ToLowerInvariant();
        if (signer is not ("hmac-sha256" or "bearer" or "none"))
            missing.Add($"{group}.Signer(仅 hmac-sha256/bearer/none)");
        if (signer == "hmac-sha256" && string.IsNullOrWhiteSpace(ep.ApiSecret))
            missing.Add($"{group}.ApiSecret(hmac 签名必需)");
        if (ep.TimeoutSeconds <= 0) missing.Add($"{group}.TimeoutSeconds(需 >0)");
    }
}
