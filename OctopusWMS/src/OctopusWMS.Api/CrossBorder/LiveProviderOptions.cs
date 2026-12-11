namespace OctopusWMS.Api.CrossBorder;

/// <summary>
/// FIX-04：live 通道凭证契约。所有值只从配置读取，不入库、不进日志、不出现在 diagnostics 响应。
/// simulated 模式忽略这些配置；live 模式由 LiveCredentialValidator 在启动时强制校验。
/// </summary>
public class LiveProviderOptions
{
    public LiveEndpointOptions Channel { get; set; } = new();
    public LiveEndpointOptions Shipping { get; set; } = new();
    public LiveEndpointOptions Customs { get; set; } = new();
    public LiveRetryOptions Retry { get; set; } = new();
}

/// <summary>单个 live 端点的连接与签名配置。</summary>
public class LiveEndpointOptions
{
    /// <summary>完整基础地址（如 https://sellingpartnerapi-na.amazon.com）。</summary>
    public string Endpoint { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string ApiSecret { get; set; } = string.Empty;
    /// <summary>hmac-sha256 / bearer / none；默认 hmac-sha256。</summary>
    public string Signer { get; set; } = "hmac-sha256";
    public int TimeoutSeconds { get; set; } = 15;
}

public class LiveRetryOptions
{
    public int MaxRetries { get; set; } = 3;
    public int BaseDelayMs { get; set; } = 200;
}

/// <summary>live 通道结构化错误：状态码 + 响应摘要 + 原因码，绝不携带凭证。</summary>
public sealed class LiveProviderException : Exception
{
    public LiveProviderException(int statusCode, string bodyExcerpt, string reason)
        : base($"LIVE provider error ({reason}, HTTP {statusCode}): {bodyExcerpt}")
    {
        StatusCode = statusCode;
        BodyExcerpt = bodyExcerpt;
        Reason = reason;
    }

    public int StatusCode { get; }
    public string BodyExcerpt { get; }
    public string Reason { get; }
}
