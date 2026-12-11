namespace OctopusWMS.Api.CrossBorder;

/// <summary>CB-41 仿真沙箱配置；默认 simulated，可用配置切换到 live（真实凭证尚未接入）。</summary>
public class CrossBorderOptions
{
    public string Mode { get; set; } = "simulated";
    public bool FailChannel { get; set; }
    public bool FailShipping { get; set; }
    public bool FailCustoms { get; set; }
    /// <summary>FIX-04：live 模式凭证与端点配置；simulated 模式忽略。</summary>
    public LiveProviderOptions Live { get; set; } = new();

    public bool IsLive => Mode.Equals("live", StringComparison.OrdinalIgnoreCase);
}

public record CrossBorderOrderQuery(string Platform, string? ShopId, DateTime? Since);
public record CrossBorderOrderItem(string PlatformSku, decimal Quantity, decimal UnitPrice);
public record CrossBorderOrder(
    string ExternalOrderNo, string Platform, DateTime OrderDate,
    string? BuyerCountry, decimal TotalAmount, string Currency,
    IReadOnlyList<CrossBorderOrderItem> Items);

/// <summary>渠道拉单契约（CB-18 跨境订单接入按此实现）。</summary>
public interface IChannelAdapter
{
    string Mode { get; }
    Task<IReadOnlyList<CrossBorderOrder>> FetchOrdersAsync(CrossBorderOrderQuery query, CancellationToken ct = default);
}

public record ShippingRequest(string OrderNo, string DestinationCountry, decimal WeightKg, string WarehouseCode);
public record ShippingLabel(string TrackingNo, string Carrier, string LabelUrl);

/// <summary>国际面单契约（CB-21 物流商接入按此实现）。</summary>
public interface IShippingProvider
{
    string Mode { get; }
    Task<ShippingLabel> CreateLabelAsync(ShippingRequest request, CancellationToken ct = default);
}

public record CustomsDeclarationRequest(
    string OrderNo, string HsCode, string DeclareNameEn, decimal DeclareValue, string OriginCountry);
public record CustomsDeclarationResult(string DeclarationNo, string Status);

/// <summary>报关申报契约（后续 P1 清关链路按此实现）。</summary>
public interface ICustomsProvider
{
    string Mode { get; }
    Task<CustomsDeclarationResult> DeclareAsync(CustomsDeclarationRequest request, CancellationToken ct = default);
}
