using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 采购审批通过后，WMS 只能创建待收货单，不能直接增加库存；
/// 真正收货（含部分收货）完成后才通知 FIN 生成应付。
/// </summary>
public class PurchaseInboundWebhookTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string WmsSecret = "wms-shared-secret-dev";

    private static string Sign(string body, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    }

    private static async Task<HttpResponseMessage> PostWmsSigned(HttpClient client, string path, object payload)
    {
        var body = JsonSerializer.Serialize(payload);
        using var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("X-Wms-Signature", Sign(body, WmsSecret));
        return await client.SendAsync(req);
    }

    private static object PurchasePayload(long purchaseId) => new
    {
        mesPurchaseOrderId = purchaseId,
        purchaseCode = $"PO-P2P-{purchaseId}",
        mesSupplierId = 17L,
        supplierName = "采购闭环供应商",
        totalAmount = 1250m,
        warehouseCode = "WH-003",
        createdBy = 3L,
        items = new[]
        {
            new { mesPurchaseItemId = 101L, plmProductId = 1L, productName = "采购件A", spec = "A", unit = "件", quantity = 2m, unitPrice = 500m },
            new { mesPurchaseItemId = 102L, plmProductId = 2L, productName = "采购件B", spec = "B", unit = "件", quantity = 5m, unitPrice = 50m },
        },
    };

    [Fact]
    public async Task PurchaseApproved_CreatesPendingInboundIdempotently_WithoutPostingStock()
    {
        using var factory = new WmsTestFactory();
        using var client = factory.CreateClient();
        var purchaseId = Random.Shared.NextInt64(6_000_000, 6_999_999);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            db.BondedLedgers.RemoveRange(db.BondedLedgers);
            await db.SaveChangesAsync();
        }

        var before = 0;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            before = db.BondedLedgers.Count();
        }

        var first = await PostWmsSigned(client, "/api/webhook/purchase-order-approved", PurchasePayload(purchaseId));
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstDoc = await first.Content.ReadFromJsonAsync<JsonDocument>(Json);
        firstDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var inboundId = firstDoc.RootElement.GetProperty("data").GetProperty("inboundId").GetInt64();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var inbound = db.InboundOrders.Include(x => x.Items).Single(x => x.InboundId == inboundId);
            inbound.InboundType.Should().Be("purchase");
            inbound.Status.Should().Be("pending");
            inbound.MesPurchaseOrderId.Should().Be(purchaseId);
            inbound.MesSupplierId.Should().Be(17);
            inbound.PurchaseAmount.Should().Be(1250m);
            inbound.Items.Should().HaveCount(2);
            inbound.Items.All(x => x.ReceivedQty == 0).Should().BeTrue();
            inbound.Items.Select(x => x.MesPurchaseItemId).Should().BeEquivalentTo(new long?[] { 101, 102 });
            inbound.Items.Select(x => x.PurchaseUnitPrice).Should().BeEquivalentTo(new decimal?[] { 500m, 50m });
            db.BondedLedgers.Count().Should().Be(before, "待收货单不能提前写入库存流水");
            db.BondedLedgers.Any(x => x.RefNo == inbound.InboundCode).Should().BeFalse();
        }

        var again = await PostWmsSigned(client, "/api/webhook/purchase-order-approved", PurchasePayload(purchaseId));
        var againDoc = await again.Content.ReadFromJsonAsync<JsonDocument>(Json);
        againDoc!.RootElement.GetProperty("data").GetProperty("inboundId").GetInt64().Should().Be(inboundId);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            db.InboundOrders.Count(x => x.MesPurchaseOrderId == purchaseId).Should().Be(1);
        }
    }

    [Fact]
    public async Task PartialThenFullReceipt_PostsStockOnlyOnReceipt_AndNotifiesFinOnceWhenComplete()
    {
        var captured = new CapturingHandler();
        using var baseFactory = new WmsTestFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Webhooks:FinBaseUrl"] = "http://fin.test",
                    ["Webhooks:FinSecret"] = "fin-shared-secret-dev",
                }));
            builder.ConfigureServices(services =>
                services.AddSingleton<IHttpClientFactory>(new CapturingHttpClientFactory(captured)));
        });
        using var client = factory.CreateClient();
        var purchaseId = Random.Shared.NextInt64(6_000_000, 6_999_999);

        var created = await PostWmsSigned(client, "/api/webhook/purchase-order-approved", PurchasePayload(purchaseId));
        var createdDoc = await created.Content.ReadFromJsonAsync<JsonDocument>(Json);
        createdDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var inboundId = createdDoc.RootElement.GetProperty("data").GetProperty("inboundId").GetInt64();

        long itemA;
        long itemB;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var items = db.InboundItems.Where(x => x.InboundId == inboundId).OrderBy(x => x.ItemId).ToList();
            itemA = items[0].ItemId;
            itemB = items[1].ItemId;
        }

        // 第一次只收一部分，Inbound 应收货中；更新 FIN 的收货快照，但仍不能生成 AP。
        var first = await client.PutAsJsonAsync($"/api/inbound/{inboundId}/receive",
            new[] { new { itemId = itemA, receivedQty = 1m, locationId = (long?)null } });
        var firstDoc = await first.Content.ReadFromJsonAsync<JsonDocument>(Json);
        firstDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        firstDoc.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("receiving");
        captured.Requests.Should().ContainSingle(x => x.Path == "/api/webhook/mes/purchase-received");
        using (var partialBody = JsonDocument.Parse(
                   captured.Requests.Single(x => x.Path == "/api/webhook/mes/purchase-received").Body))
        {
            partialBody.RootElement.GetProperty("receiptStatus").GetString().Should().Be("receiving");
            var partialItems = partialBody.RootElement.GetProperty("items").EnumerateArray().ToList();
            partialItems.Single(x => x.GetProperty("mesPurchaseItemId").GetInt64() == 101)
                .GetProperty("receivedQty").GetDecimal().Should().Be(1m);
            partialItems.Single(x => x.GetProperty("mesPurchaseItemId").GetInt64() == 102)
                .GetProperty("receivedQty").GetDecimal().Should().Be(0m);
        }

        // 第二次收齐剩余数量，才完成并发出应付事件。
        var second = await client.PutAsJsonAsync($"/api/inbound/{inboundId}/receive", new[]
        {
            new { itemId = itemA, receivedQty = 1m, locationId = (long?)null },
            new { itemId = itemB, receivedQty = 5m, locationId = (long?)null },
        });
        var secondDoc = await second.Content.ReadFromJsonAsync<JsonDocument>(Json);
        secondDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        secondDoc.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("completed");

        var finRequests = captured.Requests.Where(x => x.Path == "/api/webhook/mes/purchase-received").ToList();
        finRequests.Should().HaveCount(2, "每次部分收货都应更新 FIN 的累计收货快照");
        var fin = finRequests[^1];
        using var body = JsonDocument.Parse(fin.Body);
        body.RootElement.GetProperty("mesPurchaseOrderId").GetInt64().Should().Be(purchaseId);
        body.RootElement.GetProperty("supplierId").GetInt64().Should().Be(17);
        body.RootElement.GetProperty("supplierName").GetString().Should().Be("采购闭环供应商");
        body.RootElement.GetProperty("amount").GetDecimal().Should().Be(1250m);
        var finItems = body.RootElement.GetProperty("items").EnumerateArray().ToList();
        finItems.Should().HaveCount(2);
        finItems[0].GetProperty("mesPurchaseItemId").GetInt64().Should().Be(101);
        finItems[0].GetProperty("orderedQty").GetDecimal().Should().Be(2m);
        finItems[0].GetProperty("receivedQty").GetDecimal().Should().Be(2m);
        finItems[0].GetProperty("unitPrice").GetDecimal().Should().Be(500m);
        finItems[0].GetProperty("receivedQty").GetDecimal().Should().Be(2m);
        finItems[1].GetProperty("receivedQty").GetDecimal().Should().Be(5m);
        fin.Signature.Should().StartWith("sha256=");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var inbound = db.InboundOrders.Include(x => x.Items).Single(x => x.InboundId == inboundId);
            inbound.Items.Should().OnlyContain(x => x.ReceivedQty == x.ExpectedQty);
        }
    }

    [Fact]
    public async Task PurchaseApproved_InvalidSignature_IsRejected()
    {
        using var factory = new WmsTestFactory();
        using var client = factory.CreateClient();
        var purchaseId = Random.Shared.NextInt64(6_000_000, 6_999_999);
        var body = JsonSerializer.Serialize(PurchasePayload(purchaseId));
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/webhook/purchase-order-approved")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("X-Wms-Signature", Sign(body, "wrong-secret"));
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.InboundOrders.Any(x => x.MesPurchaseOrderId == purchaseId).Should().BeFalse();
    }

    private sealed record CapturedRequest(string Path, string Body, string? Signature);

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new CapturedRequest(
                request.RequestUri?.AbsolutePath ?? "",
                body,
                request.Headers.TryGetValues("X-Fin-Signature", out var values) ? values.FirstOrDefault() : null));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"code":200,"msg":"ok","data":{}}""", Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class CapturingHttpClientFactory(CapturingHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
