using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusWMS.Api.Services;

/// <summary>
/// WMS → OMS 内部锁库查询客户端（HMAC 签名，与 InventoryPushService 推送 OMS 的签名口径一致）。
/// OMS 不可用或未配置地址时静默降级为空，不阻塞库存查询。
/// </summary>
public sealed class OmsOrderLockClient(
    IHttpClientFactory factory,
    IConfiguration config,
    ILogger<OmsOrderLockClient> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private string? BaseUrl => config["Webhooks:OmsBaseUrl"]?.TrimEnd('/');
    private string Secret => config["Webhooks:OmsSecret"] ?? "";

    public async Task<Dictionary<string, int>> GetSummaryAsync(
        IEnumerable<(string Sku, string WarehouseCode)> keys, CancellationToken ct = default)
    {
        var list = keys.Where(k => !string.IsNullOrWhiteSpace(k.Sku) && !string.IsNullOrWhiteSpace(k.WarehouseCode))
            .Select(k => new { sku = k.Sku.Trim(), warehouseCode = k.WarehouseCode.Trim() })
            .Distinct().ToList();
        if (list.Count == 0 || string.IsNullOrWhiteSpace(BaseUrl)) return new Dictionary<string, int>();

        var body = JsonSerializer.Serialize(new { keys = list }, JsonOpts);
        using var resp = await SendAsync("/api/internal/wms/order-locks/summary", body, ct);
        if (resp is null) return new Dictionary<string, int>();
        var json = await resp.Content.ReadAsStringAsync(ct);
        var wrapper = JsonSerializer.Deserialize<SummaryResponse>(json, JsonOpts);
        return wrapper is { Code: 200, Data: not null } ? wrapper.Data : new Dictionary<string, int>();
    }

    public async Task<WmsOmsLockDetailDto?> GetDetailAsync(string sku, string warehouseCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(BaseUrl)) return null;
        var body = JsonSerializer.Serialize(new { sku, warehouseCode }, JsonOpts);
        using var resp = await SendAsync("/api/internal/wms/order-locks/detail", body, ct);
        if (resp is null) return null;
        var json = await resp.Content.ReadAsStringAsync(ct);
        var wrapper = JsonSerializer.Deserialize<DetailResponse>(json, JsonOpts);
        return wrapper is { Code: 200, Data: not null } ? wrapper.Data : null;
    }

    private async Task<HttpResponseMessage?> SendAsync(string path, string body, CancellationToken ct)
    {
        try
        {
            var client = factory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(3);
            using var req = new HttpRequestMessage(HttpMethod.Post, BaseUrl + path)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.TryAddWithoutValidation("X-Oms-Signature", ComputeHmac(body, Secret));
            var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("[CrossSystem] WMS → OMS 锁库查询返回 HTTP {Status}", (int)resp.StatusCode);
                return null;
            }
            return resp;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[CrossSystem] WMS → OMS 锁库查询不可达，降级为空");
            return null;
        }
    }

    public static string ComputeHmac(string body, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    }

    private sealed class SummaryResponse
    {
        public int Code { get; set; }
        public Dictionary<string, int>? Data { get; set; }
    }

    private sealed class DetailResponse
    {
        public int Code { get; set; }
        public WmsOmsLockDetailDto? Data { get; set; }
    }
}

public sealed record WmsOmsLockDetailDto(
    string Sku, string WarehouseCode, int TotalQuantity, List<WmsOmsLockRowDto> Rows);

public sealed record WmsOmsLockRowDto(
    long LockId, long OrderId, string OrderNo, string CustomerName, string ShopName,
    string ChannelSkuCode, string WarehouseCode, int Quantity,
    DateTime LockedAt, DateTime? ExpiresAt, string OrderStatus,
    string SalesName, string OwnerCompany, string OwnerDept, string? GroupNo);
