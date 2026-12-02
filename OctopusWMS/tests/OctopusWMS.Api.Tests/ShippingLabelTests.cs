using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// CB-21 国际面单与物流商：出库后生成仿真面单+tracking、报关随单写入、
/// 与出库单一一对应（重复生成幂等）、轨迹回传。
/// </summary>
public class ShippingLabelTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public ShippingLabelTests(WmsTestFactory factory)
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

    private long ShippedCrossBorderOrder()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var warehouse = db.Warehouses.First(x => x.WarehouseCode == "WH-CN-NINGBO");
        var order = new WmsOutboundOrder
        {
            OutboundType = "sales", WarehouseId = warehouse.WarehouseId,
            StockType = "bonded", Status = "shipped", DestinationCountry = "DE",
            PackageWeight = 3m, PackageVolume = 0.2m, ParcelCount = 1,
            DeclareInfoJson = $"{{\"destinationCountry\":\"DE\",\"lines\":[{{\"HsCode\":\"{DemoPlmCatalog.Dress.HsCode}\",\"DeclareValue\":{DemoPlmCatalog.Dress.DeclareValue}}}]}}",
            Recipient = "CB21 Buyer", CreatedBy = 1, CreatedAt = DateTime.UtcNow,
            ShippedAt = DateTime.UtcNow,
            Items = new List<WmsOutboundItem>
            {
                new() { PlmProductId = DemoPlmCatalog.Dress.ProductId, ProductName = DemoPlmCatalog.Dress.ProductName, RequestedQty = 2, ShippedQty = 2 },
            },
        };
        db.OutboundOrders.Add(order);
        db.SaveChanges();
        return order.OutboundId;
    }

    [Fact]
    public async Task CreateLabel_GeneratesTracking_AndIsIdempotent()
    {
        var outboundId = ShippedCrossBorderOrder();

        var (code, label, _) = await Read(await _client.PostAsync($"/api/shipping-labels/outbound/{outboundId}", null));
        code.Should().Be(200);
        label.GetProperty("trackingNo").GetString().Should().NotBeNullOrEmpty();
        label.GetProperty("carrier").GetString().Should().NotBeNullOrEmpty();
        label.GetProperty("customsDocsJson").GetString().Should().Contain(DemoPlmCatalog.Dress.HsCode);
        long labelId = label.GetProperty("labelId").GetInt64();

        // 重复生成返回同一张面单（唯一索引 + 幂等判断）
        var (code2, label2, _) = await Read(await _client.PostAsync($"/api/shipping-labels/outbound/{outboundId}", null));
        code2.Should().Be(200);
        label2.GetProperty("labelId").GetInt64().Should().Be(labelId);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.ShippingLabels.Count(x => x.OutboundId == outboundId).Should().Be(1);
    }

    [Fact]
    public async Task AdvanceTracking_UpdatesDeliveryStatus()
    {
        var outboundId = ShippedCrossBorderOrder();
        var (_, label, _) = await Read(await _client.PostAsync($"/api/shipping-labels/outbound/{outboundId}", null));
        long labelId = label.GetProperty("labelId").GetInt64();

        var (code, updated, _) = await Read(await _client.PutAsJsonAsync(
            $"/api/shipping-labels/{labelId}/tracking", new { status = "delivered" }));
        code.Should().Be(200);
        updated.GetProperty("status").GetString().Should().Be("delivered");
        updated.GetProperty("deliveredAt").ValueKind.Should().NotBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task CreateLabel_OnPendingOrder_IsRejected()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var warehouse = db.Warehouses.First(x => x.WarehouseCode == "WH-CN-NINGBO");
        var order = new WmsOutboundOrder
        {
            OutboundType = "sales", WarehouseId = warehouse.WarehouseId, Status = "pending",
            DestinationCountry = "DE", CreatedBy = 1, CreatedAt = DateTime.UtcNow,
        };
        db.OutboundOrders.Add(order);
        db.SaveChanges();

        var (code, _, msg) = await Read(await _client.PostAsync($"/api/shipping-labels/outbound/{order.OutboundId}", null));
        code.Should().Be(400);
        msg.Should().Contain("已出库");
    }
}
