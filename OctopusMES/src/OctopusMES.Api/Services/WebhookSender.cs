using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusMES.Api.Services;

public class WebhookSender(IHttpClientFactory factory, IConfiguration config, ILogger<WebhookSender> logger)
{
    public void PostToWms(string path, object payload)
    {
        var baseUrl = config["Webhooks:WmsBaseUrl"];
        if (string.IsNullOrEmpty(baseUrl)) return;
        var secret = config["Webhooks:WmsSecret"] ?? "";
        FireAndForget(baseUrl + path, payload, "X-Wms-Signature", secret);
    }

    /// <summary>P9 — 推送到 UMC 统一通知中心（工单完工等业务事件）</summary>
    public void PostToUmcNotify(long userId, string source, string type, string title,
        string? message = null, string? linkUrl = null, string? payloadJson = null)
    {
        var baseUrl = config["Webhooks:UmcBaseUrl"];
        if (string.IsNullOrEmpty(baseUrl)) return;
        var secret = config["Webhooks:UmcNotifySecret"] ?? "";
        FireAndForget(baseUrl + "/api/internal/notify",
            new { userId, source, type, title, message, linkUrl, payloadJson },
            "X-Notify-Signature", secret);
    }

    private void FireAndForget(string url, object payload, string sigHeader, string secret)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var body = JsonSerializer.Serialize(payload);
                var sig = ComputeHmac(body, secret);
                var req = new HttpRequestMessage(HttpMethod.Post, url)
                    { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                req.Headers.TryAddWithoutValidation(sigHeader, sig);
                using var resp = await factory.CreateClient().SendAsync(req);
                if (!resp.IsSuccessStatusCode)
                    logger.LogWarning("Webhook {Url} returned {Status}", url, resp.StatusCode);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Webhook {Url} failed", url);
            }
        });
    }

    private static string ComputeHmac(string body, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLower();
    }

    /// <summary>供 MES 发件箱调用：仅 HTTP 成功且业务 code=200 才算送达。</summary>
    public async Task<(bool Ok, string? Error)> DeliverAsync(
        string target, string path, string body, CancellationToken ct = default)
    {
        var (baseUrl, secret, header) = target switch
        {
            "WMS" => (config["Webhooks:WmsBaseUrl"], config["Webhooks:WmsSecret"] ?? "", "X-Wms-Signature"),
            "FIN" => (config["Webhooks:FinBaseUrl"], config["Webhooks:FinSecret"] ?? "", "X-Fin-Signature"),
            _ => ("", "", ""),
        };
        if (string.IsNullOrWhiteSpace(baseUrl)) return (false, $"未配置 {target} 地址");
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + path)
                { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation(header, ComputeHmac(body, secret));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var resp = await factory.CreateClient().SendAsync(req, timeout.Token);
            var text = await resp.Content.ReadAsStringAsync(timeout.Token);
            if (!resp.IsSuccessStatusCode) return (false, $"HTTP {(int)resp.StatusCode}: {text[..Math.Min(text.Length, 200)]}");
            using var doc = JsonDocument.Parse(text);
            var ok = doc.RootElement.TryGetProperty("code", out var code) && code.GetInt32() == 200;
            return ok ? (true, null) : (false, text[..Math.Min(text.Length, 300)]);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "MES outbox delivery to {Target} {Path} failed", target, path);
            return (false, ex.Message);
        }
    }
}
