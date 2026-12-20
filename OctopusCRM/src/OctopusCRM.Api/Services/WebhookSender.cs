using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusCRM.Api.Services;

public class WebhookSender(IHttpClientFactory factory, IConfiguration config, ILogger<WebhookSender> logger)
{
    public void PostToWms(string path, object payload)
    {
        var baseUrl = config["Webhooks:WmsBaseUrl"];
        if (string.IsNullOrEmpty(baseUrl)) return;
        var secret = config["Webhooks:WmsSecret"] ?? "";
        FireAndForget(baseUrl + path, payload, "X-Wms-Signature", secret);
    }

    public void PostToMes(string path, object payload)
    {
        var baseUrl = config["Webhooks:MesBaseUrl"];
        if (string.IsNullOrEmpty(baseUrl)) return;
        var secret = config["Webhooks:MesSecret"] ?? "";
        FireAndForget(baseUrl + path, payload, "X-Mes-Signature", secret);
    }

    /// <summary>Q3-① — 推送到 FIN（发货生成 AR / 回款核销应收）</summary>
    public void PostToFin(string path, object payload)
    {
        var baseUrl = config["Webhooks:FinBaseUrl"];
        if (string.IsNullOrEmpty(baseUrl)) return;
        var secret = config["Webhooks:FinSecret"] ?? "";
        FireAndForget(baseUrl + path, payload, "X-Fin-Signature", secret);
    }

    /// <summary>需要确认结果的 FIN 回调（例如回款核销）。失败时由业务层保留可补偿信息，不能静默成功。</summary>
    public async Task<bool> PostToFinAsync(string path, object payload, CancellationToken ct = default)
    {
        var baseUrl = config["Webhooks:FinBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return false;
        var secret = config["Webhooks:FinSecret"] ?? "";
        try
        {
            var body = JsonSerializer.Serialize(payload);
            using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + path)
                { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("X-Fin-Signature", ComputeHmac(body, secret));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var resp = await factory.CreateClient().SendAsync(req, timeout.Token);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("FIN callback {Url} returned HTTP {Status}", path, (int)resp.StatusCode);
                return false;
            }
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(timeout.Token));
            return doc.RootElement.TryGetProperty("code", out var code) && code.GetInt32() == 200;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "FIN callback {Url} failed", path);
            return false;
        }
    }

    /// <summary>P9 — 推送到 UMC 统一通知中心</summary>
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

    /// <summary>供 CRM 发件箱调用：仅 HTTP 成功且业务 code=200 才视为送达。</summary>
    public async Task<(bool Ok, string? Error)> DeliverAsync(
        string target, string path, string body, CancellationToken ct = default)
    {
        var (baseUrl, secret, header) = target switch
        {
            "WMS" => (config["Webhooks:WmsBaseUrl"], config["Webhooks:WmsSecret"] ?? "", "X-Wms-Signature"),
            "MES" => (config["Webhooks:MesBaseUrl"], config["Webhooks:MesSecret"] ?? "", "X-Mes-Signature"),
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
            logger.LogWarning(ex, "CRM outbox delivery to {Target} {Path} failed", target, path);
            return (false, ex.Message);
        }
    }

    private static string ComputeHmac(string body, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLower();
    }
}
