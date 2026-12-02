namespace OctopusWMS.Api.CrossBorder;

/// <summary>
/// CB-41：切换到 live 模式时的占位实现。未接入真实凭证前显式失败，
/// 避免把仿真数据误当成真实平台/物流商/海关回执。
/// </summary>
public sealed class LiveChannelAdapter : IChannelAdapter
{
    public string Mode => "live";
    public Task<IReadOnlyList<CrossBorderOrder>> FetchOrdersAsync(CrossBorderOrderQuery query, CancellationToken ct = default) =>
        throw new NotSupportedException("LIVE 渠道适配器尚未接入真实平台凭证");
}

public sealed class LiveShippingProvider : IShippingProvider
{
    public string Mode => "live";
    public Task<ShippingLabel> CreateLabelAsync(ShippingRequest request, CancellationToken ct = default) =>
        throw new NotSupportedException("LIVE 物流商尚未接入真实账号与面单接口");
}

public sealed class LiveCustomsProvider : ICustomsProvider
{
    public string Mode => "live";
    public Task<CustomsDeclarationResult> DeclareAsync(CustomsDeclarationRequest request, CancellationToken ct = default) =>
        throw new NotSupportedException("LIVE 报关通道尚未接入海关/清关行凭证");
}
