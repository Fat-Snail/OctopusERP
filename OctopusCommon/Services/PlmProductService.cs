using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OctopusCommon.Security;

namespace OctopusCommon.Services;

/// <summary>
/// 各子系统读取 PLM 商品主数据（图片/类目/属性/SKU/成本/上下架态）的共享客户端。
///
/// 设计（与 UmcUserService 一致）：
/// - IHttpClientFactory + 3s 超时，未配置地址直接返回空，不阻塞列表页；
/// - 失败降级：PLM 不可达时前端只显示本地快照，不白屏；
/// - HMAC-SHA256 签名头 X-Plm-Signature，密钥取 Webhooks:PlmSecret；
/// - 批量优先：列表页用 GetBatchAsync 一次拉取，避免 N+1。
/// </summary>
public class PlmProductService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private readonly IHttpClientFactory _httpFactory;
    private readonly IConfiguration _config;
    private readonly ILogger<PlmProductService> _logger;
    private readonly string _source;

    public PlmProductService(
        IHttpClientFactory httpFactory,
        IConfiguration config,
        ILogger<PlmProductService> logger,
        string? source = null)
    {
        _httpFactory = httpFactory;
        _config = config;
        _logger = logger;
        _source = source ?? config["Octopus:SystemName"] ?? "APP";
        CrossSystemStatus.Register(config, logger, _source, "PLM", "Webhooks:PlmBaseUrl", warnWhenMissing: false);
    }

    public async Task<PlmProductSnapshot?> GetAsync(long plmProductId)
    {
        if (plmProductId <= 0) return null;
        var rows = await GetBatchAsync([plmProductId]);
        return rows.FirstOrDefault(x => x.ProductId == plmProductId);
    }

    public async Task<IReadOnlyList<PlmProductSnapshot>> GetBatchAsync(IEnumerable<long> productIds)
    {
        var ids = productIds.Where(x => x > 0).Distinct().Take(200).ToList();
        if (ids.Count == 0) return [];

        var baseUrl = _config["Webhooks:PlmBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            _logger.LogDebug("PLM 商品详情未配置 (Webhooks:PlmBaseUrl)，跳过跨系统聚合");
            return [];
        }

        try
        {
            var client = _httpFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(3);
            var body = JsonSerializer.Serialize(new { productIds = ids });
            using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl.TrimEnd('/') + "/api/product/internal/batch")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            var secret = _config["Webhooks:PlmSecret"] ?? "";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var sig = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body)));
            req.Headers.Add("X-Plm-Signature", "sha256=" + sig);

            using var resp = await client.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                CrossSystemStatus.Record(_source, "PLM", $"HTTP {(int)resp.StatusCode}", DateTimeOffset.UtcNow);
                _logger.LogWarning("PLM 商品详情返回 HTTP {Status}", (int)resp.StatusCode);
                return [];
            }

            var json = await resp.Content.ReadAsStringAsync();
            var wrapper = JsonSerializer.Deserialize<Wrapper<List<PlmProductSnapshot>>>(json, JsonOpts);
            CrossSystemStatus.Record(_source, "PLM", null, DateTimeOffset.UtcNow);
            return wrapper?.Data ?? [];
        }
        catch (Exception ex)
        {
            CrossSystemStatus.Record(_source, "PLM", ex.Message, DateTimeOffset.UtcNow);
            _logger.LogWarning(ex, "PLM 商品详情不可达，使用本地快照");
            return [];
        }
    }

    private sealed class Wrapper<T>
    {
        public int Code { get; set; }
        public string? Msg { get; set; }
        public T? Data { get; set; }
    }
}

/// <summary>下游系统侧的 PLM 商品展示快照（与 PLM InternalProductDto 对齐）。</summary>
public sealed class PlmProductSnapshot
{
    public long ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string? MainImage { get; set; }
    public string? Description { get; set; }
    public Dictionary<string, string> Attributes { get; set; } = new();
    public string Status { get; set; } = string.Empty;
    public string? StyleCode { get; set; }
    public string? SeasonCode { get; set; }
    public string? Series { get; set; }
    public string? SourceChannel { get; set; }
    public List<PlmSkuSnapshot> Skus { get; set; } = [];
    /// <summary>下游系统可据此拼出 PLM 前端跳转地址。</summary>
    public string PlmUrl => $"http://localhost:5175/product/detail?id={ProductId}";
}

public sealed class PlmSkuSnapshot
{
    public long SkuId { get; set; }
    public string SkuCode { get; set; } = string.Empty;
    public string? Barcode { get; set; }
    public decimal Price { get; set; }
    public decimal? CostPrice { get; set; }
    public int Stock { get; set; }
    public int Status { get; set; }
    public Dictionary<string, string> SaleAttributes { get; set; } = new();
}
