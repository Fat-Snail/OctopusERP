using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-22 轨迹追踪：事件采集 → 面单状态 → 异常告警闭环 → OMS 回传。</summary>
public class TrackingTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public TrackingTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static async Task<(int Code, JsonElement Data, string Msg)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"),
            doc.RootElement.GetProperty("msg").GetString() ?? "");
    }

    private long NewLabelId()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var order = new WmsOutboundOrder
        {
            OutboundType = "sales", WarehouseId = db.Warehouses.First(x => x.WarehouseCode == "WH-CN-NINGBO").WarehouseId,
            StockType = "bonded", Status = "shipped", DestinationCountry = "DE",
            CreatedBy = 1, CreatedAt = DateTime.UtcNow, ShippedAt = DateTime.UtcNow,
            Items = new List<WmsOutboundItem>
            {
                new() { PlmProductId = DemoPlmCatalog.Dress.ProductId, ProductName = DemoPlmCatalog.Dress.ProductName, RequestedQty = 1, ShippedQty = 1 },
            },
        };
        db.OutboundOrders.Add(order);
        db.SaveChanges();
        db.ShippingLabels.Add(new WmsShippingLabel
        {
            LabelNo = $"LBL-TRACK-{Guid.NewGuid():N}", OutboundId = order.OutboundId,
            OutboundCode = order.OutboundCode, TrackingNo = $"TRACK-{Guid.NewGuid():N}",
            Carrier = "SIM-DHL", LabelUrl = "sim://label", CustomsDocsJson = "{}",
            DestinationCountry = "DE", Status = "in_transit", ShippedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
        });
        db.SaveChanges();
        return db.ShippingLabels.OrderByDescending(x => x.LabelId).First().LabelId;
    }

    [Fact]
    public async Task Seed_HasTrackingEventsAndAlerts()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.TrackingEvents.Count().Should().BeGreaterThan(0);
        db.TrackingAlerts.Count().Should().BeGreaterThan(0);
        db.ShippingLabels.Any(x => x.LabelNo == "LBL-DEMO-0001").Should().BeTrue();
    }

    [Fact]
    public async Task AppendEvent_AdvancesLabel_AndIsQueryable()
    {
        var labelId = NewLabelId();
        var (code, _, _) = await Read(await _client.PostAsJsonAsync($"/api/tracking/labels/{labelId}/events",
            new { status = "out_for_delivery", location = "Munich Hub", description = "派送中" }));
        code.Should().Be(200);

        var (listCode, events, _) = await Read(await _client.GetAsync($"/api/tracking/labels/{labelId}/events"));
        listCode.Should().Be(200);
        events.GetArrayLength().Should().Be(1);
        events[0].GetProperty("status").GetString().Should().Be("out_for_delivery");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.ShippingLabels.Find(labelId)!.Status.Should().Be("in_transit");
    }

    [Fact]
    public async Task DeliveredEvent_SetsDeliveredAt_AndTerminalRejectsFurtherEvents()
    {
        var labelId = NewLabelId();
        await _client.PostAsJsonAsync($"/api/tracking/labels/{labelId}/events", new { status = "delivered", description = "妥投" });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var label = db.ShippingLabels.Find(labelId)!;
        label.Status.Should().Be("delivered");
        label.DeliveredAt.Should().NotBeNull();

        var (code, _, msg) = await Read(await _client.PostAsJsonAsync($"/api/tracking/labels/{labelId}/events", new { status = "in_transit" }));
        code.Should().Be(400);
        msg.Should().Contain("终态");
    }

    [Fact]
    public async Task ExceptionEvent_CreatesCriticalAlert_AndCanBeClosed()
    {
        var labelId = NewLabelId();
        var (code, evt, _) = await Read(await _client.PostAsJsonAsync($"/api/tracking/labels/{labelId}/events",
            new { status = "exception", exceptionType = "lost", description = "包裹丢失" }));
        code.Should().Be(200);
        evt.GetProperty("exceptionType").GetString().Should().Be("lost");

        var (_, alerts, _) = await Read(await _client.GetAsync("/api/tracking/alerts?status=open"));
        var lost = alerts.GetProperty("rows").EnumerateArray().Last(x => x.GetProperty("alertType").GetString() == "lost");
        lost.GetProperty("severity").GetString().Should().Be("critical");
        long alertId = lost.GetProperty("alertId").GetInt64();

        var (closeCode, closed, _) = await Read(await _client.PutAsJsonAsync($"/api/tracking/alerts/{alertId}/close", new { note = "已补发" }));
        closeCode.Should().Be(200);
        closed.GetProperty("status").GetString().Should().Be("closed");
        closed.GetProperty("closeNote").GetString().Should().Be("已补发");
    }

    [Fact]
    public async Task InvalidStatus_OrMissingExceptionType_AreRejected()
    {
        var labelId = NewLabelId();
        var badStatus = await Read(await _client.PostAsJsonAsync($"/api/tracking/labels/{labelId}/events", new { status = "teleported" }));
        badStatus.Code.Should().Be(400);
        badStatus.Msg.Should().Contain("非法轨迹状态");

        var missingType = await Read(await _client.PostAsJsonAsync($"/api/tracking/labels/{labelId}/events", new { status = "exception" }));
        missingType.Code.Should().Be(400);
        missingType.Msg.Should().Contain("异常类型");
    }
}
