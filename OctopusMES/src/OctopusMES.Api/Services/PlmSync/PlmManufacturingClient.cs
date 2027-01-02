using System.Net.Http.Json;
using System.Text;

namespace OctopusMES.Api.Services.PlmSync;

public interface IPlmManufacturingClient
{
    Task<ManufacturingPayload> GetReleasedAsync(long productId, long manufacturingVersionId, CancellationToken ct);
}

public sealed class PlmManufacturingClient(IHttpClientFactory httpFactory, IConfiguration config) : IPlmManufacturingClient
{
    public async Task<ManufacturingPayload> GetReleasedAsync(long productId, long manufacturingVersionId, CancellationToken ct)
    {
        var client = httpFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(10);
        var baseUrl = config["Plm:BaseUrl"] ?? "http://localhost:5003";
        var path = $"/api/manufacturing/products/{productId}/versions/{manufacturingVersionId}";

        // PLM 侧该端点已改为 HMAC 内部通道（不再匿名开放），签名与 PLM 验签保持一致：
        // sha256 = HMAC("GET\n{path}", Webhooks:PlmSecret)
        // 注意：Plm:SharedSecret 是 PLM 通知 MES 的入站密钥（X-PLM-Secret），两把密钥不能混用。
        var secret = config["Webhooks:PlmSecret"] ?? config["Plm:SharedSecret"] ?? "plm-shared-secret-dev";
        var canonical = $"GET\n{path}";
        var signature = Convert.ToHexString(
            System.Security.Cryptography.HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(canonical)));

        using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl.TrimEnd('/') + path);
        request.Headers.Add("X-Plm-Signature", "sha256=" + signature.ToLowerInvariant());

        using var response = await client.SendAsync(request, ct);
        var payload = await response.Content.ReadFromJsonAsync<ApiWrapper<ManufacturingPayload>>(ct);
        if (payload?.Code != 200 || payload.Data is null)
            throw new PlmSyncException("PLM_PAYLOAD_UNAVAILABLE", payload?.Msg ?? "PLM 已发布制造版本读取失败", true);
        return payload.Data;
    }

    private sealed record ApiWrapper<T>(int Code, string? Msg, T? Data);
}
