using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.CrossBorder;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// CB-42 阶段一门禁：仿真跨境订单全链路端到端 —— 
/// 拉单（IChannelAdapter 仿真）→ 选仓（CB-19 路由）→ 申报校验/打包（CB-20）→ 出库扣库存 →
/// 国际面单（CB-21 IShippingProvider）→ 轨迹回传。验证保税/完税不串账、在途不进可售。
/// </summary>
public class CrossBorderE2ETests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CrossBorderE2ETests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static async Task<(int Code, JsonElement Data, string Msg)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(),
            doc.RootElement.GetProperty("data"),
            doc.RootElement.GetProperty("msg").GetString() ?? "");
    }

    [Fact]
    public async Task FullChain_CrossBorderOrder_ToLabelAndTracking()
    {
        // ① 拉单：仿真渠道返回带目的国的订单
        using (var scope = _factory.Services.CreateScope())
        {
            var channel = scope.ServiceProvider.GetRequiredService<IChannelAdapter>();
            var orders = await channel.FetchOrdersAsync(new CrossBorderOrderQuery("SHOPIFY", "EU-SHOP", null));
            orders.Should().NotBeEmpty();
            orders.Should().OnlyContain(o =>
                !string.IsNullOrWhiteSpace(o.BuyerCountry) && o.BuyerCountry!.Length == 2
                && !string.IsNullOrWhiteSpace(o.Currency));
        }

        // ② 选仓：德国订单命中保税仓规则
        var (routeCode, route, _) = await Read(await _client.PostAsJsonAsync("/api/fulfillment/route",
            new { orderNo = "E2E-DE-0001", destinationCountry = "DE", requiredQty = 5m }));
        routeCode.Should().Be(200);
        route.GetProperty("result").GetString().Should().Be("matched");
        long warehouseId = route.GetProperty("warehouseId").GetInt64();

        // ③ 记录出库前保税/完税库存，验证出库只扣保税
        decimal bondedBefore, dutyPaidBefore;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var invs = db.Inventories.Where(i => i.WarehouseId == warehouseId).ToList();
            bondedBefore = invs.Where(i => i.StockStatus == "available" && i.CustomsStatus == "bonded").Sum(i => i.Quantity);
            dutyPaidBefore = invs.Where(i => i.StockStatus == "available" && i.CustomsStatus == "duty_paid").Sum(i => i.Quantity);
        }

        // ④ 创建跨境出库单（PLM 5 法式碎花连衣裙已建档，见 DemoPlmCatalog）→ 申报校验 → 打包
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var order = new WmsOutboundOrder
            {
                OutboundType = "cross_border", WarehouseId = warehouseId, StockType = "bonded",
                DestinationCountry = "DE", Status = "pending", Recipient = "E2E Buyer",
                CreatedBy = 1, CreatedAt = DateTime.UtcNow,
                Items = new List<WmsOutboundItem>
                {
                    new() { PlmProductId = DemoPlmCatalog.Dress.ProductId, ProductName = DemoPlmCatalog.Dress.ProductName, RequestedQty = 5 },
                },
            };
            db.OutboundOrders.Add(order);
            db.SaveChanges();
        }
        long outboundId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            outboundId = db.OutboundOrders.OrderByDescending(x => x.OutboundId).First().OutboundId;
        }

        var (declCode, _, _) = await Read(await _client.GetAsync($"/api/outbound/{outboundId}/declaration"));
        declCode.Should().Be(200);
        var (packCode, _, _) = await Read(await _client.PutAsJsonAsync($"/api/outbound/{outboundId}/pack",
            new { weightKg = 2.5m, volumeM3 = 0.1m, parcelCount = 1 }));
        packCode.Should().Be(200);

        // ⑤ 出库发货
        var (shipCode, _, _) = await Read(await _client.PutAsync($"/api/outbound/{outboundId}/ship", null));
        shipCode.Should().Be(200);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var invs = db.Inventories.Where(i => i.WarehouseId == warehouseId).ToList();
            var bondedAfter = invs.Where(i => i.StockStatus == "available" && i.CustomsStatus == "bonded").Sum(i => i.Quantity);
            var dutyPaidAfter = invs.Where(i => i.StockStatus == "available" && i.CustomsStatus == "duty_paid").Sum(i => i.Quantity);
            bondedAfter.Should().Be(bondedBefore - 5m, "跨境出库只扣保税库存");
            dutyPaidAfter.Should().Be(dutyPaidBefore, "完税库存不得被扣减");
        }

        // ⑥ 生成国际面单 → ⑦ 轨迹回传
        var (labelCode, label, _) = await Read(await _client.PostAsync($"/api/shipping-labels/outbound/{outboundId}", null));
        labelCode.Should().Be(200);
        label.GetProperty("trackingNo").GetString().Should().NotBeNullOrEmpty();
        label.GetProperty("customsDocsJson").GetString().Should().Contain("HsCode");
        long labelId = label.GetProperty("labelId").GetInt64();

        var (trackCode, tracked, _) = await Read(await _client.PutAsJsonAsync(
            $"/api/shipping-labels/{labelId}/tracking", new { status = "delivered" }));
        trackCode.Should().Be(200);
        tracked.GetProperty("status").GetString().Should().Be("delivered");
    }

    [Fact]
    public async Task Diagnostics_AllSimulatedComponentsReady()
    {
        var (code, data, _) = await Read(await _client.GetAsync("/api/cross-border/diagnostics"));
        code.Should().Be(200);
        var components = data.GetProperty("components").EnumerateArray().ToList();
        components.Should().HaveCount(3);
        components.Should().OnlyContain(c =>
            c.GetProperty("mode").GetString() == "simulated" && c.GetProperty("ready").GetBoolean());
    }
}
