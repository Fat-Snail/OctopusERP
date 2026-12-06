using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OctopusRetail.Api.Dtos;

namespace OctopusRetail.Api.Services;

/// <summary>
/// 读取 PLM 商品主数据（复用 PLM 已有的 HMAC 内部批量端点
/// <c>POST /api/product/internal/batch</c>，鉴权头 <c>X-Plm-Signature</c>）。
/// 只读——商城不通过本客户端改 PLM 主数据。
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
        var secret = Secret;
        if (secret is null)
        {
            logger.LogWarning("Retail 未配置 PLM 内部密钥（Webhooks:PlmSecret），跳过取商品");
            return null;
        }

        // 签名体与发送体必须完全一致（PLM 对原始 body 做 HMAC）
        var body = JsonSerializer.Serialize(new PlmBatchRequest { ProductIds = new[] { productId } });
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var sig = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body)));

        var client = factory.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/api/product/internal/batch")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("X-Plm-Signature", "sha256=" + sig);

        var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            logger.LogWarning("PLM 商品批量端点返回 {Status}", (int)resp.StatusCode);
            return null;
        }

        var wrapper = await resp.Content.ReadFromJsonAsync<ApiWrapper<List<PlmProductDto>>>(cancellationToken: ct);
        return wrapper?.Data?.FirstOrDefault();
    }
}