using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OctopusCommon.Security;

namespace OctopusPLM.Api.Services;

/// <summary>
/// P1b：PLM 读取 WMS 分仓实时仓储明细。3s 超时 + 失败降级，WMS 不可达时返回空列表。
/// HMAC 签名消息为商品 ID，与 WMS by-product/{id}/detail 端点约定一致。
/// </summary>
public class WmsStockService(IHttpClientFactory httpFactory, IConfiguration config, ILogger<WmsStockService> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public async Task<IReadOnlyList<WmsStockDetail>> GetDetailAsync(long productId)
    {
        if (productId <= 0) return [];
        var baseUrl = config["Webhooks:WmsBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            logger.LogDebug("WMS 地址未配置 (Webhooks:WmsBaseUrl)，跳过实时仓储聚合");
            return [];
        }

        try
        {
            var client = httpFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(3);
            var secret = config["Webhooks:WmsSecret"] ?? "";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var sig = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(productId.ToString())));

            using var req = new HttpRequestMessage(
                HttpMethod.Get,
                baseUrl.TrimEnd('/') + $"/api/inventory/by-product/{productId}/detail?signature=sha256={sig}");
            using var resp = await client.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                CrossSystemStatus.Record("PLM", "WMS", $"HTTP {(int)resp.StatusCode}", DateTimeOffset.UtcNow);
                return [];
            }

            var json = await resp.Content.ReadAsStringAsync();
            var wrapper = JsonSerializer.Deserialize<Wrapper<List<WmsStockDetail>>>(json, JsonOpts);
            CrossSystemStatus.Record("PLM", "WMS", null, DateTimeOffset.UtcNow);
            return wrapper?.Data ?? [];
        }
        catch (Exception ex)
        {
            CrossSystemStatus.Record("PLM", "WMS", ex.Message, DateTimeOffset.UtcNow);
            logger.LogWarning(ex, "WMS 实时仓储不可达");
            return [];
        }
    }

    private sealed class Wrapper<T>
    {
        public int Code { get; set; }
        public T? Data { get; set; }
    }
}

public sealed record WmsStockDetail(
    long WarehouseId,
    string WarehouseName,
    string CountryCode,
    string StockType,
    string Sku,
    decimal Quantity,
    decimal LockedQty,
    decimal AvailableQty,
    decimal InTransitQty,
    decimal SafetyStock,
    string AgeBucket);
