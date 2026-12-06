using System.Text;
using System.Text.Json;
using OctopusCommon.Security;
using OctopusRetail.Api.Dtos;

namespace OctopusRetail.Api.Services;

/// <summary>
/// 调用 WMS 内部库存端点（Task 0 新增）：
/// - <c>GET /api/inventory/internal/by-product/{plmProductId}</c> 列库存行
/// - <c>POST /api/inventory/internal/{id}/freeze-delta</c> 增量冻结/释放
/// 鉴权头 <c>X-Internal-Secret</c>（与 WMS 共用 InternalApiSecret）。
/// </summary>
public class WmsClient(
    IHttpClientFactory factory,
    IConfiguration config,
    IHostEnvironment env,
    ILogger<WmsClient> logger)
{
    private string BaseUrl => config["Retail:WmsBaseUrl"] ?? "http://localhost:5005";
    private string? Secret => InternalApiSecret.Resolve(config, env);

    public async Task<List<WmsInventoryRow>> GetRowsByProductAsync(long plmProductId, CancellationToken ct = default)
    {
        var secret = Secret;
        if (secret is null) { logger.LogWarning("Retail 未配置内部密钥，跳过查询 WMS 库存"); return new(); }

        var client = factory.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Get,
            $"{BaseUrl}/api/inventory/internal/by-product/{plmProductId}");
        req.Headers.TryAddWithoutValidation("X-Internal-Secret", secret);

        var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return new();

        var wrapper = await resp.Content.ReadFromJsonAsync<ApiWrapper<List<WmsInventoryRow>>>(cancellationToken: ct);
        return wrapper?.Data ?? new();
    }

    /// <summary>增量冻结/释放；超界或失败返回 null。</summary>
    public async Task<WmsInventoryRow?> FreezeDeltaAsync(long inventoryId, decimal delta, CancellationToken ct = default)
    {
        var secret = Secret;
        if (secret is null) { logger.LogWarning("Retail 未配置内部密钥，跳过 WMS 冻结"); return null; }

        var body = JsonSerializer.Serialize(new { delta });
        var client = factory.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Post,
            $"{BaseUrl}/api/inventory/internal/{inventoryId}/freeze-delta")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("X-Internal-Secret", secret);

        var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;

        var wrapper = await resp.Content.ReadFromJsonAsync<ApiWrapper<WmsInventoryRow>>(cancellationToken: ct);
        return wrapper is { Code: 200 } ? wrapper.Data : null;
    }
}