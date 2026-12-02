using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

public class WebhookSender(IHttpClientFactory factory, IConfiguration config, ILogger<WebhookSender> logger)
{
    public void PostToCrm(string path, object payload)
    {
        var baseUrl = config["Webhooks:CrmBaseUrl"];
        if (string.IsNullOrEmpty(baseUrl)) return;
        var secret = config["Webhooks:CrmSecret"] ?? "";
        FireAndForget(baseUrl + path, payload, "X-Crm-Signature", secret);
    }

    public void PostToMes(string path, object payload)
    {
        var baseUrl = config["Webhooks:MesBaseUrl"];
        if (string.IsNullOrEmpty(baseUrl)) return;
        var secret = config["Webhooks:MesSecret"] ?? "";
        FireAndForget(baseUrl + path, payload, "X-Mes-Signature", secret);
    }

    /// <summary>CB-04 — 双金额过账到 FIN 凭证。未配置地址时静默跳过。</summary>
    public void PostToFin(string path, object payload)
    {
        var baseUrl = config["Webhooks:FinBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return;
        var secret = config["Webhooks:FinSecret"] ?? "";
        FireAndForget(baseUrl.TrimEnd('/') + path, payload, "X-Fin-Signature", secret);
    }

    /// <summary>CB-22 — 物流轨迹回传 OMS（由 OMS 再回传平台）。未配置地址时静默跳过。</summary>
    public void PostToOms(string path, object payload)
    {
        var baseUrl = config["Webhooks:OmsBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return;
        var secret = config["Webhooks:OmsSecret"] ?? "";
        FireAndForget(baseUrl.TrimEnd('/') + path, payload, "X-Oms-Signature", secret);
    }

    /// <summary>P9 — 推送到 UMC 统一通知中心（库存预警/出库完成等业务事件）</summary>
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
}
