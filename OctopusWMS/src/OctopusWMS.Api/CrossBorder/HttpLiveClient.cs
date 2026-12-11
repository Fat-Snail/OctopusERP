using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusWMS.Api.CrossBorder;

/// <summary>
/// FIX-04：live 通道的统一 HTTP 横切能力——HMAC/Bearer 签名、指数退避重试、幂等键、超时、结构化错误。
/// 与具体平台协议解耦；协议映射由各 Provider 负责。凭证只从传入的 endpoint 配置读取，不记日志。
/// </summary>
public class HttpLiveClient(IHttpClientFactory factory, ILogger<HttpLiveClient> logger)
{
    // 仅这些状态码重试：网络层异常 / 408 / 429 / 5xx。4xx 业务错误不重试。
    private static bool IsRetryable(HttpStatusCode code) =>
        code is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
        or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway
        or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    public async Task<T> SendAsync<T>(
        LiveEndpointOptions endpoint,
        HttpMethod method,
        string path,
        object? payload,
        LiveRetryOptions retry,
        CancellationToken ct = default)
    {
        ValidateEndpoint(endpoint);

        var url = endpoint.Endpoint.TrimEnd('/') + "/" + path.TrimStart('/');
        var body = payload is null ? "" : JsonSerializer.Serialize(payload);
        var timeout = TimeSpan.FromSeconds(endpoint.TimeoutSeconds > 0 ? endpoint.TimeoutSeconds : 15);
        // 幂等键：由 method+path+body 确定性生成，保证同一逻辑请求跨重试恒等，避免重复扣费/重复下单。
        var idempotencyKey = Deterministic.Code("LIVE", $"{method.Method}|{path}|{body}");

        var attempt = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            using var req = new HttpRequestMessage(method, url);
            if (!string.IsNullOrEmpty(body))
                req.Content = new StringContent(body, Encoding.UTF8, "application/json");
            Sign(req, body, endpoint);
            req.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(timeout);
                using var resp = await factory.CreateClient().SendAsync(req, timeoutCts.Token);

                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync(ct);
                    if (string.IsNullOrWhiteSpace(json)) return default!;
                    return JsonSerializer.Deserialize<T>(json) ?? default!;
                }

                var excerpt = Truncate(await resp.Content.ReadAsStringAsync(ct));
                if (IsRetryable(resp.StatusCode) && attempt < Math.Max(0, retry.MaxRetries))
                {
                    logger.LogWarning("LIVE {Path} HTTP {Status} 可重试（第 {Attempt} 次）", path, (int)resp.StatusCode, attempt + 1);
                    await Backoff(attempt, retry, ct);
                    attempt++;
                    continue;
                }
                throw new LiveProviderException((int)resp.StatusCode, excerpt, "upstream_http_error");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                if (attempt < Math.Max(0, retry.MaxRetries))
                {
                    logger.LogWarning("LIVE {Path} 超时（第 {Attempt} 次）", path, attempt + 1);
                    await Backoff(attempt, retry, ct);
                    attempt++;
                    continue;
                }
                throw new LiveProviderException(408, "request timeout", "timeout");
            }
            catch (HttpRequestException ex)
            {
                if (attempt < Math.Max(0, retry.MaxRetries))
                {
                    logger.LogWarning(ex, "LIVE {Path} 网络异常（第 {Attempt} 次）", path, attempt + 1);
                    await Backoff(attempt, retry, ct);
                    attempt++;
                    continue;
                }
                throw new LiveProviderException(0, "network error", "network");
            }
        }
    }

    private static void ValidateEndpoint(LiveEndpointOptions endpoint)
    {
        // 运行期二次防护：即便 DI 校验被绕过，也绝不带着空凭证发请求、绝不回退 simulated。
        if (string.IsNullOrWhiteSpace(endpoint.Endpoint))
            throw new LiveProviderException(0, "endpoint not configured", "credential_missing");
        if (string.IsNullOrWhiteSpace(endpoint.ApiKey))
            throw new LiveProviderException(0, "api key not configured", "credential_missing");
    }

    private static void Sign(HttpRequestMessage req, string body, LiveEndpointOptions endpoint)
    {
        switch (endpoint.Signer?.Trim().ToLowerInvariant())
        {
            case "bearer":
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + endpoint.ApiKey);
                break;
            case "none":
                break;
            default: // hmac-sha256
            {
                using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(endpoint.ApiSecret ?? ""));
                var sig = "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
                req.Headers.TryAddWithoutValidation("X-Live-Signature", sig);
                req.Headers.TryAddWithoutValidation("X-Live-Api-Key", endpoint.ApiKey);
                break;
            }
        }
    }

    private static async Task Backoff(int attempt, LiveRetryOptions retry, CancellationToken ct)
    {
        var baseMs = Math.Max(1, retry.BaseDelayMs);
        var delay = TimeSpan.FromMilliseconds(Math.Min(baseMs * Math.Pow(2, attempt), 30_000));
        await Task.Delay(delay, ct);
    }

    private static string Truncate(string s) => s.Length <= 512 ? s : s[..512] + "…";
}
