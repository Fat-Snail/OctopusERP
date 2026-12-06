using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OctopusRetail.Api.Dtos;

namespace OctopusRetail.Api.Services;

/// <summary>
/// 读取 PLM 商品（复用 PLM 的 HMAC 内部端点，鉴权头 <c>X-Plm-Signature</c>）。
/// 支持按 ID 批量取快照、以及按关键字搜索（供商城选品）。只读。
/// </summary>
public class PlmClient(
    IHttpClientFactory factory,
    IConfiguration config,
    IHostEnvironment env,
    ILogger<PlmClient> logger)
{
    private string BaseUrl => config["Retail:PlmBaseUrl"] ?? "http://localhost:5003";

    private string? Secret =>
        !string.IsNullOrWhiteSpace(config["Webhooks:PlmSecret"])
            ? config["Webhooks:PlmSecret"]
            : env.IsDevelopment() || env.IsEnvironment("Test") ? "plm-shared-secret-dev" : null;

    public async Task<PlmProductDto?> GetProductAsync(long productId, CancellationToken ct = default)
    {
        var body = JsonSerializer.Serialize(new PlmBatchRequest { ProductIds = new[] { productId } });
        var wrapper = await PostSignedAsync<List<PlmProductDto>>("/api/product/internal/batch", body, ct);
        return wrapper?.Data?.FirstOrDefault();
    }

    public async Task<PlmSearchData> SearchProductsAsync(string? keyword, int page = 1, int size = 20, CancellationToken ct = default)
    {
        var body = JsonSerializer.Serialize(new PlmSearchRequest { Keyword = keyword, Page = page, Size = size });
        var wrapper = await PostSignedAsync<PlmSearchData>("/api/product/internal/search", body, ct);
        return wrapper?.Data ?? new PlmSearchData();
    }

    /// <summary>POST 到 PLM 内部端点并带 HMAC 签名（签名体与发送体完全一致）。失败返回 null。</summary>
    private async Task<ApiWrapper<T>?> PostSignedAsync<T>(string path, string body, CancellationToken ct)
    {
        var secret = Secret;
        if (secret is null)
        {
            logger.LogWarning("Retail 未配置 PLM 内部密钥（Webhooks:PlmSecret），跳过调用 {Path}", path);
            return null;
        }

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var sig = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body)));

        var client = factory.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}{path}")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("X-Plm-Signature", "sha256=" + sig);

        var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            logger.LogWarning("PLM {Path} 返回 {Status}", path, (int)resp.StatusCode);
            return null;
        }
        return await resp.Content.ReadFromJsonAsync<ApiWrapper<T>>(cancellationToken: ct);
    }
}