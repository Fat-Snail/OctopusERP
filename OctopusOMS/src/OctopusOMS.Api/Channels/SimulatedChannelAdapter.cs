using System.Collections.Concurrent;

namespace OctopusOMS.Api.Channels;

/// <summary>
/// 通用仿真渠道适配器（FR-17）：为尚无开放平台凭证的渠道（拼多多/抖音小店等）提供确定性沙箱，
/// 覆盖 IChannelAdapter 的拉单 / 发货回传 / 库存回写全链路。凭证到位后，
/// 子类可覆写 FetchOrdersAsync/PushShipmentAsync/PushStockAsync 接入真实开放平台 API，
/// 或沿用 Simulated 模式直接运行（与淘宝 adapter 的 simulated 策略一致）。
/// </summary>
public class SimulatedChannelAdapter : IChannelAdapter
{
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, ChannelShipmentInfo> _shipments = new();
    private readonly ConcurrentDictionary<string, List<ChannelStockSyncItem>> _stocks = new();

    public SimulatedChannelAdapter(string channelCode, ILogger logger)
    {
        ChannelCode = channelCode;
        _logger = logger;
    }

    public string ChannelCode { get; }

    /// <summary>仿真模式标识；真实 API 接入后可改为 live。</summary>
    public virtual string Mode => "simulated";

    public IReadOnlyDictionary<string, ChannelShipmentInfo> PushedShipments =>
        new Dictionary<string, ChannelShipmentInfo>(_shipments);

    public IReadOnlyDictionary<string, List<ChannelStockSyncItem>> PushedStocks =>
        new Dictionary<string, List<ChannelStockSyncItem>>(_stocks);

    /// <summary>按渠道码生成可重复的仿真订单（2 笔已付款 + 1 笔未付款）。</summary>
    protected virtual List<ChannelOrderDto> BuildOrders() =>
    [
        new($"{ChannelCode}-2026-0001", new DateTime(2026, 11, 20, 9, 30, 0, DateTimeKind.Utc),
            $"{ChannelCode}买家甲", "138****0001", "浙江省杭州市西湖区文三路 1 号",
            1980m, 1980m, "CNY",
            [new ChannelOrderItemDto($"{ChannelCode}-SKU-001", "全棉卫衣面料", "280g/蓝色", 40, 49.5m)]),
        new($"{ChannelCode}-2026-0002", new DateTime(2026, 11, 21, 14, 10, 0, DateTimeKind.Utc),
            $"{ChannelCode}买家乙", "139****0002", "广东省广州市天河区沙箱大道 88 号",
            3250m, 3250m, "CNY",
            [new ChannelOrderItemDto($"{ChannelCode}-SKU-002", "涤纶尼龙面料", "210T/黑色", 50, 65m)]),
        new($"{ChannelCode}-2026-0003", new DateTime(2026, 11, 22, 10, 5, 0, DateTimeKind.Utc),
            $"{ChannelCode}买家丙", "137****0003", "四川省成都市高新区沙箱街 5 号",
            880m, 0m, "CNY",
            [new ChannelOrderItemDto($"{ChannelCode}-SKU-003", "针织T恤坯布", "32支/白色", 20, 44m)]),
    ];

    public Task<IReadOnlyList<ChannelOrderDto>> FetchOrdersAsync(ChannelFetchQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<ChannelOrderDto> result = BuildOrders()
            .Where(o => query.Since == null || o.OrderDate >= query.Since.Value)
            .ToList();
        _logger.LogInformation("[{Channel}] simulated fetch: {Count} orders", ChannelCode, result.Count);
        return Task.FromResult(result);
    }

    public Task<ChannelShipmentResult> PushShipmentAsync(ChannelShipmentInfo shipment, CancellationToken ct = default)
    {
        _shipments[shipment.ExternalOrderNo] = shipment;
        _logger.LogInformation("[{Channel}] simulated shipment: {OrderNo} {Tracking}", ChannelCode,
            shipment.ExternalOrderNo, shipment.TrackingNo);
        return Task.FromResult(new ChannelShipmentResult(true, $"{ChannelCode} simulated shipment recorded"));
    }

    public Task<ChannelShipmentResult> PushStockAsync(IReadOnlyList<ChannelStockSyncItem> items, CancellationToken ct = default)
    {
        var batch = $"stock-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        _stocks[batch] = items.ToList();
        _logger.LogInformation("[{Channel}] simulated stock sync: batch={Batch} items={Count}",
            ChannelCode, batch, items.Count);
        return Task.FromResult(new ChannelShipmentResult(true, $"{ChannelCode} simulated stock recorded ({items.Count} items)"));
    }
}

/// <summary>拼多多 adapter（FR-17）：仿真模式落地，凭证到位后接入拼多多开放平台 API。</summary>
public sealed class PddChannelAdapter(ILogger<PddChannelAdapter> logger)
    : SimulatedChannelAdapter("PDD", logger);

/// <summary>抖音小店 adapter（FR-17）：仿真模式落地，凭证到位后接入抖音开放平台 API。</summary>
public sealed class DouyinChannelAdapter(ILogger<DouyinChannelAdapter> logger)
    : SimulatedChannelAdapter("DOUYIN", logger);

/// <summary>京东 JOS adapter（FR-16）：仿真模式落地，凭证到位后接入京东开放平台 JOS API。</summary>
public sealed class JosChannelAdapter(ILogger<JosChannelAdapter> logger)
    : SimulatedChannelAdapter("JD", logger);
