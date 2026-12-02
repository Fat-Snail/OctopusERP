using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusOMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>CB-22 OMS 接收 WMS 轨迹：幂等落库、匹配订单更新状态、平台回传结果留痕。</summary>
public class TrackingWebhookTests : IClassFixture<OmsTestFactory>
{
    private readonly OmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public TrackingWebhookTests(OmsTestFactory factory)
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

    private static object Payload(long labelId, string trackingNo, string status, DateTime eventAt)
        => new { labelId, trackingNo, carrier = "SIM-DHL", destinationCountry = "DE", status, exceptionType = (string?)null, eventAt };

    [Fact]
    public async Task Webhook_UnmatchedTracking_IsStoredIdempotently()
    {
        var trackingNo = $"TRACK-UNMATCH-{Guid.NewGuid():N}";
        var eventAt = DateTime.UtcNow;
        var (code, data, _) = await Read(await _client.PostAsJsonAsync("/api/webhook/wms/tracking",
            Payload(91001, trackingNo, "in_transit", eventAt)));
        code.Should().Be(200);
        data.GetProperty("matchStatus").GetString().Should().Be("unmatched");
        data.GetProperty("platformPushStatus").GetString().Should().Be("skipped");

        var (again, _, msg) = await Read(await _client.PostAsJsonAsync("/api/webhook/wms/tracking",
            Payload(91001, trackingNo, "in_transit", eventAt)));
        again.Should().Be(200);
        msg.Should().Contain("重复");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        db.TrackingEvents.Count(x => x.WmsLabelId == 91001).Should().Be(1);
    }

    [Fact]
    public async Task Webhook_MatchedOrder_UpdatesTrackingStatus_AndPushesToPlatform()
    {
        long orderId;
        var trackingNo = $"TRACK-MATCH-{Guid.NewGuid():N}";
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
            var order = db.Orders.Include(x => x.Shop).First();
            order.TrackingNo = trackingNo;
            order.TrackingStatus = "in_transit";
            db.SaveChanges();
            orderId = order.OrderId;
        }

        var (code, data, _) = await Read(await _client.PostAsJsonAsync("/api/webhook/wms/tracking",
            Payload(91002, trackingNo, "delivered", DateTime.UtcNow)));
        code.Should().Be(200);
        data.GetProperty("matchStatus").GetString().Should().Be("matched");
        data.GetProperty("platformPushStatus").GetString().Should().Be("sent");

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<OmsDbContext>();
        verifyDb.Orders.Find(orderId)!.TrackingStatus.Should().Be("delivered");
    }

    [Fact]
    public async Task Webhook_RejectsMissingTrackingNo()
    {
        var (code, _, msg) = await Read(await _client.PostAsJsonAsync("/api/webhook/wms/tracking",
            new { labelId = 91003L, trackingNo = "", status = "in_transit", eventAt = DateTime.UtcNow }));
        code.Should().Be(400);
        msg.Should().Contain("运单号");
    }
}
