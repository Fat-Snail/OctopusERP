using FluentAssertions;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OctopusOMS.Api.Channels;

namespace OctopusOMS.Api.Tests;

/// <summary>FR-16 京东 / FR-17 拼多多、抖音小店 adapter：诊断注册、仿真拉单与发货/库存回写全链路。</summary>
public class AdditionalChannelAdapterTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private readonly OmsTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public AdditionalChannelAdapterTests(OmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Diagnostics_ShowJdPddAndDouyinAsSimulated()
    {
        var resp = await _client.GetAsync("/api/channel-sync/adapters");
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        var adapters = doc.RootElement.GetProperty("data").EnumerateArray().ToList();

        adapters.Should().Contain(a =>
            a.GetProperty("channelCode").GetString() == "JD" &&
            a.GetProperty("mode").GetString() == "simulated");
        adapters.Should().Contain(a =>
            a.GetProperty("channelCode").GetString() == "PDD" &&
            a.GetProperty("mode").GetString() == "simulated");
        adapters.Should().Contain(a =>
            a.GetProperty("channelCode").GetString() == "DOUYIN" &&
            a.GetProperty("mode").GetString() == "simulated");
    }

    [Fact]
    public void Jd_ChannelResolvesToJosAdapter()
    {
        using var scope = _factory.Services.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<ChannelAdapterFactory>();
        factory.IsSupported("JD").Should().BeTrue();
        factory.GetAdapter("JD").Should().BeOfType<JosChannelAdapter>();
    }

    [Theory]
    [InlineData("JD")]
    [InlineData("PDD")]
    [InlineData("DOUYIN")]
    public async Task Adapter_FetchesDeterministicOrders_AndRecordsPush(string code)
    {
        using var scope = _factory.Services.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<ChannelAdapterFactory>();
        var adapter = factory.GetAdapter(code);
        adapter.Should().BeAssignableTo<SimulatedChannelAdapter>();

        var orders = await adapter.FetchOrdersAsync(new ChannelFetchQuery(0, null));
        orders.Should().HaveCount(3);
        orders.Should().Contain(o => o.TotalAmount > 0 && o.PaidAmount == o.TotalAmount);
        orders.Should().Contain(o => o.PaidAmount == 0); // 未付款用于状态机拒绝路径

        var shipment = await adapter.PushShipmentAsync(
            new ChannelShipmentInfo($"{code}-SIM-1", "SF123", "顺丰"));
        shipment.Success.Should().BeTrue();

        var stock = await adapter.PushStockAsync([new ChannelStockSyncItem($"{code}-SKU-001", 42)]);
        stock.Success.Should().BeTrue();

        var simulated = (SimulatedChannelAdapter)adapter;
        simulated.PushedShipments.Should().ContainKey($"{code}-SIM-1");
        simulated.PushedStocks.Values.SelectMany(x => x)
            .Should().Contain(x => x.ChannelSkuCode == $"{code}-SKU-001" && x.Quantity == 42);
    }
}
