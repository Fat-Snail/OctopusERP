using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace OctopusWMS.Api.CrossBorder;

/// <summary>
/// FIX-04：live 模式实现。真正发起 HTTP 调用，凭证由 LiveCredentialValidator 启动时强制校验。
/// 协议映射当前为通用 JSON 反序列化（契约见 CrossBorderContracts.cs）；阶段 1 接入具体平台时
/// 在 SendAsync 前后增加平台专用 mapper（如 Amazon SP-API 签名 v4 + 字段映射），不改契约与横切基础。
/// </summary>
public sealed class LiveChannelAdapter(
    HttpLiveClient http, IOptions<CrossBorderOptions> options) : IChannelAdapter
{
    public string Mode => "live";

    public async Task<IReadOnlyList<CrossBorderOrder>> FetchOrdersAsync(CrossBorderOrderQuery query, CancellationToken ct = default)
    {
        var o = options.Value;
        var path = $"orders?platform={Uri.EscapeDataString(query.Platform)}"
                   + (string.IsNullOrWhiteSpace(query.ShopId) ? "" : $"&shopId={Uri.EscapeDataString(query.ShopId)}")
                   + (query.Since.HasValue ? $"&since={query.Since.Value:O}" : "");
        var result = await http.SendAsync<List<CrossBorderOrder>>(
            o.Live.Channel, HttpMethod.Get, path, null, o.Live.Retry, ct);
        return result ?? [];
    }
}

public sealed class LiveShippingProvider(
    HttpLiveClient http, IOptions<CrossBorderOptions> options) : IShippingProvider
{
    public string Mode => "live";

    public async Task<ShippingLabel> CreateLabelAsync(ShippingRequest request, CancellationToken ct = default)
    {
        var o = options.Value;
        var result = await http.SendAsync<ShippingLabel>(
            o.Live.Shipping, HttpMethod.Post, "labels", request, o.Live.Retry, ct);
        return result ?? throw new LiveProviderException(0, "empty label response", "empty_response");
    }
}

public sealed class LiveCustomsProvider(
    HttpLiveClient http, IOptions<CrossBorderOptions> options) : ICustomsProvider
{
    public string Mode => "live";

    public async Task<CustomsDeclarationResult> DeclareAsync(CustomsDeclarationRequest request, CancellationToken ct = default)
    {
        var o = options.Value;
        var result = await http.SendAsync<CustomsDeclarationResult>(
            o.Live.Customs, HttpMethod.Post, "declarations", request, o.Live.Retry, ct);
        return result ?? throw new LiveProviderException(0, "empty declaration response", "empty_response");
    }
}
