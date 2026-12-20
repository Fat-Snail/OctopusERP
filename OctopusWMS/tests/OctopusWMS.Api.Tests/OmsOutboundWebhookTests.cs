using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// OMS → WMS 销售出库的跨系统契约。锁住三件事：真实路由存在、签名校验、
/// 同一 OMS 订单重复下推只创建一张出库单。
/// </summary>
public class OmsOutboundWebhookTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private readonly WmsTestFactory _factory;
    private const string Secret = "wms-shared-secret-dev";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public OmsOutboundWebhookTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<HttpResponseMessage> PostSigned(string path, object payload, string secret = Secret)
    {
        var body = JsonSerializer.Serialize(payload);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var signature = "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        using var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("X-Wms-Signature", signature);
        return await _client.SendAsync(req);
    }

    private static object Payload(long omsOrderId, long plmProductId = 1, string warehouseCode = "WH-001") => new
    {
        omsOrderId,
        orderNo = $"OMS-TEST-{omsOrderId}",
        warehouseCode,
        recipient = "跨系统验收买家",
        shipAddress = "深圳市测试路 1 号",
        createdBy = 3L,
        items = new[]
        {
            new { plmProductId, productName = "iPhone 15 Pro", spec = "256GB", quantity = 1m },
        },
    };

    [Fact]
    public async Task CreateOutbound_ValidSignedRequest_CreatesOneLinkedPendingOutbound()
    {
        var omsOrderId = Random.Shared.NextInt64(8_000_000, 8_999_999);

        var first = await PostSigned("/api/webhook/oms-create-outbound", Payload(omsOrderId));
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstDoc = await first.Content.ReadFromJsonAsync<JsonDocument>(Json);
        firstDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var outboundId = firstDoc.RootElement.GetProperty("data").GetProperty("outboundId").GetInt64();
        outboundId.Should().BeGreaterThan(0);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var outbound = db.OutboundOrders.Include(x => x.Items).Include(x => x.Warehouse)
                .Single(x => x.OutboundId == outboundId);
            outbound.OmsOrderId.Should().Be(omsOrderId);
            outbound.Warehouse.Should().NotBeNull();
            outbound.Warehouse!.WarehouseCode.Should().Be("WH-001");
            outbound.Status.Should().Be("pending");
            outbound.Items.Should().ContainSingle(x => x.PlmProductId == 1 && x.RequestedQty == 1m);
        }

        // 超时重试 / 用户重复点击：必须返回同一张出库单，不重复创建。
        var second = await PostSigned("/api/webhook/oms-create-outbound", Payload(omsOrderId));
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondDoc = await second.Content.ReadFromJsonAsync<JsonDocument>(Json);
        secondDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        secondDoc.RootElement.GetProperty("data").GetProperty("outboundId").GetInt64().Should().Be(outboundId);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            db.OutboundOrders.Count(x => x.OmsOrderId == omsOrderId).Should().Be(1);
        }
    }

    [Fact]
    public async Task OmsCreateOutbound_InvalidSignature_IsRejected()
    {
        var omsOrderId = Random.Shared.NextInt64(8_000_000, 8_999_999);
        var resp = await PostSigned("/api/webhook/oms-create-outbound", Payload(omsOrderId), secret: "wrong-secret");

        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.OutboundOrders.Any(x => x.OmsOrderId == omsOrderId).Should().BeFalse();
    }

    [Fact]
    public async Task OmsCreateOutbound_MissingItems_ReturnsBusinessError()
    {
        var resp = await PostSigned("/api/webhook/oms-create-outbound", new
        {
            omsOrderId = 8_999_000L,
            orderNo = "OMS-EMPTY",
            warehouseCode = "WH-001",
            items = Array.Empty<object>(),
        });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        doc.RootElement.GetProperty("msg").GetString().Should().Contain("明细");
    }
}
