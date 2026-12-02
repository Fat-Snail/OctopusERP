namespace OctopusOMS.Api.Channels;

/// <summary>
/// CB-18 跨境平台订单接入：Amazon / Shopify / TikTok Shop / Temu 的仿真适配器。
/// 派生 SimulatedChannelAdapter，复用拉单/发货回传/库存回写的确定性沙箱，
/// 仅覆写订单样本，使其带目的国（ISO 两位码）与币种，覆盖「已映射 / 未映射 SKU」两条路径。
/// </summary>
public abstract class CrossBorderChannelAdapter : SimulatedChannelAdapter
{
    private readonly string _country;
    private readonly string _currency;

    protected CrossBorderChannelAdapter(string channelCode, ILogger logger, string country, string currency)
        : base(channelCode, logger)
    {
        _country = country;
        _currency = currency;
    }

    protected override List<ChannelOrderDto> BuildOrders()
    {
        var mappedSku = $"{ChannelCode}-SKU-MAPPED";
        var unmappedSku = $"{ChannelCode}-SKU-UNMAPPED";
        return
        [
            // 已付款 + SKU 已映射：正常跨境单，供履约路由/出库链路使用
            new($"{ChannelCode}-CB-0001", new DateTime(2026, 11, 20, 9, 30, 0, DateTimeKind.Utc),
                $"{ChannelCode}跨境买家甲", "138****1001", $"{_country} address line 1",
                1980m, 1980m, _currency,
                [new ChannelOrderItemDto(mappedSku, "跨境商品A", "标准版", 40, 49.5m)],
                _country, _currency),
            // 已付款 + 含未映射 SKU：拉单落异常单（status=exception + Remark 列出 SKU）
            new($"{ChannelCode}-CB-0002", new DateTime(2026, 11, 21, 14, 10, 0, DateTimeKind.Utc),
                $"{ChannelCode}跨境买家乙", "138****1002", $"{_country} address line 2",
                3500m, 3500m, _currency,
                [
                    new ChannelOrderItemDto(mappedSku, "跨境商品A", "标准版", 50, 60m),
                    new ChannelOrderItemDto(unmappedSku, "跨境商品B（未映射）", "标准版", 5, 100m),
                ],
                _country, _currency),
            // 未付款：状态机拒绝发货路径
            new($"{ChannelCode}-CB-0003", new DateTime(2026, 11, 22, 10, 5, 0, DateTimeKind.Utc),
                $"{ChannelCode}跨境买家丙", "138****1003", $"{_country} address line 3",
                880m, 0m, _currency,
                [new ChannelOrderItemDto(mappedSku, "跨境商品A", "标准版", 20, 44m)],
                _country, _currency),
        ];
    }
}

/// <summary>Amazon SP-API 仿真适配器（目的国 US / USD）。</summary>
public sealed class AmazonChannelAdapter(ILogger<AmazonChannelAdapter> logger)
    : CrossBorderChannelAdapter("AMAZON", logger, "US", "USD");

/// <summary>Shopify 独立站仿真适配器（目的国 DE / EUR）。</summary>
public sealed class ShopifyChannelAdapter(ILogger<ShopifyChannelAdapter> logger)
    : CrossBorderChannelAdapter("SHOPIFY", logger, "DE", "EUR");

/// <summary>TikTok Shop 仿真适配器（目的国 US / USD）。</summary>
public sealed class TikTokChannelAdapter(ILogger<TikTokChannelAdapter> logger)
    : CrossBorderChannelAdapter("TIKTOK", logger, "US", "USD");

/// <summary>Temu 仿真适配器（目的国 DE / EUR）。</summary>
public sealed class TemuChannelAdapter(ILogger<TemuChannelAdapter> logger)
    : CrossBorderChannelAdapter("TEMU", logger, "DE", "EUR");
