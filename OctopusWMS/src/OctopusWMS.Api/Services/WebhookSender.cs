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

    /// <summary>需要等待财务确认的过账事件；失败返回 false，绝不把未送达当作已过账。</summary>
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
            var ok = doc.RootElement.TryGetProperty("code", out var code) && code.GetInt32() == 200;
            if (!ok) logger.LogWarning("FIN callback {Url} returned business failure: {Body}", path, doc.RootElement.ToString());
            return ok;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "FIN callback {Url} failed", path);
            return false;
        }
    }

    /// <summary>发件箱投递：按目标解析地址/密钥，返回 HTTP 或业务层失败原因。</summary>
    public async Task<(bool Ok, string? Error)> DeliverAsync(
        string target, string path, string body, CancellationToken ct = default)
    {
        var (baseUrl, secret, header) = target switch
        {
            "OMS" => (config["Webhooks:OmsBaseUrl"], config["Webhooks:OmsSecret"] ?? "", "X-Oms-Signature"),
            "FIN" => (config["Webhooks:FinBaseUrl"], config["Webhooks:FinSecret"] ?? "", "X-Fin-Signature"),
            "CRM" => (config["Webhooks:CrmBaseUrl"], config["Webhooks:CrmSecret"] ?? "", "X-Crm-Signature"),
            "MES" => (config["Webhooks:MesBaseUrl"], config["Webhooks:MesSecret"] ?? "", "X-Mes-Signature"),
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
            logger.LogWarning(ex, "Outbox delivery to {Target} {Path} failed", target, path);
            return (false, ex.Message);
        }
    }

    /// <summary>CB-22 — 物流轨迹回传 OMS（由 OMS 再回传平台）。未配置地址时静默跳过。</summary>
    public void PostToOms(string path, object payload)
    {
        var baseUrl = config["Webhooks:OmsBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return;
        var secret = config["Webhooks:OmsSecret"] ?? "";
        FireAndForget(baseUrl.TrimEnd('/') + path, payload, "X-Oms-Signature", secret);
    }

    /// <summary>
    /// 需要确认结果的 OMS 业务回调（如发货回写）。只有 HTTP 与业务 code 都为 200 才返回 true；
    /// 与历史通知型回调不同，本方法不会静默吞掉失败，由调用方记录待补偿状态。
    /// </summary>
    public async Task<bool> PostToOmsAsync(string path, object payload, CancellationToken ct = default)
    {
        var baseUrl = config["Webhooks:OmsBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return false;
        var secret = config["Webhooks:OmsSecret"] ?? "";
        try
        {
            var body = JsonSerializer.Serialize(payload);
            using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + path)
                { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.TryAddWithoutValidation("X-Oms-Signature", ComputeHmac(body, secret));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var resp = await factory.CreateClient().SendAsync(req, timeout.Token);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("OMS callback {Url} returned HTTP {Status}", path, (int)resp.StatusCode);
                return false;
            }

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(timeout.Token));
            var ok = doc.RootElement.TryGetProperty("code", out var code) && code.GetInt32() == 200;
            if (!ok) logger.LogWarning("OMS callback {Url} returned business failure: {Body}", path, doc.RootElement.ToString());
            return ok;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "OMS callback {Url} failed", path);
            return false;
        }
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
