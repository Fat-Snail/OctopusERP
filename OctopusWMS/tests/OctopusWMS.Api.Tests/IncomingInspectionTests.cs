using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>采购来料必须先进待检库存，质检合格/不合格数量分别转可售与不良品。</summary>
public class IncomingInspectionTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Secret = "wms-shared-secret-dev";

    private static async Task<HttpResponseMessage> PostSigned(HttpClient client, string path, object payload)
    {
        var body = JsonSerializer.Serialize(payload);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(Secret));
        using var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("X-Wms-Signature",
            "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant());
        return await client.SendAsync(req);
    }

    [Fact]
    public async Task PurchaseReceipt_GoesToInspection_AndDispositionSplitsAvailableAndDefect()
    {
        using var factory = new WmsTestFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var purchaseId = Random.Shared.NextInt64(5_000_000, 5_999_999);
        var created = await PostSigned(client, "/api/webhook/purchase-order-approved", new
        {
            mesPurchaseOrderId = purchaseId, purchaseCode = $"PO-IQC-{purchaseId}",
            mesSupplierId = 17L, supplierName = "来料检验供应商", totalAmount = 500m,
            warehouseCode = "WH-003", createdBy = 1L,
            items = new[]
            {
                new { mesPurchaseItemId = 201L, plmProductId = 1L, productName = "来料检验件", spec = "A", unit = "件", quantity = 5m, unitPrice = 100m },
            },
        });
        var createdDoc = await created.Content.ReadFromJsonAsync<JsonDocument>(Json);
        var inboundId = createdDoc!.RootElement.GetProperty("data").GetProperty("inboundId").GetInt64();
        long itemId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            itemId = db.InboundItems.Single(x => x.InboundId == inboundId).ItemId;
        }

        var receive = await client.PutAsJsonAsync($"/api/inbound/{inboundId}/receive",
            new[] { new { itemId, receivedQty = 5m, locationId = (long?)null } });
        (await receive.Content.ReadFromJsonAsync<JsonDocument>(Json))!.RootElement.GetProperty("code").GetInt32().Should().Be(200);

        long qcId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var qc = db.QcOrders.Single(x => x.SourceType == "incoming" && x.SourceInboundId == inboundId);
            qc.Status.Should().Be("pending");
            qc.Quantity.Should().Be(5m);
            qc.AcceptedQty.Should().Be(0m);
            qcId = qc.QcOrderId;

            var inspect = db.Inventories.Single(x => x.WarehouseId == 3 && x.ProductName == "来料检验件"
                && x.StockStatus == StockStatuses.Inspect && x.CustomsStatus == CustomsStatuses.None);
            inspect.Quantity.Should().Be(5m, "收货不能直接进入可售库存");
            db.Inventories.Any(x => x.WarehouseId == 3 && x.ProductName == "来料检验件"
                && x.StockStatus == StockStatuses.Available).Should().BeFalse();
        }

        var wrongTotal = await client.PutAsJsonAsync($"/api/qc-orders/{qcId}/incoming-result",
            new { acceptedQty = 4m, rejectedQty = 0m, note = "数量不对" });
        (await wrongTotal.Content.ReadFromJsonAsync<JsonDocument>(Json))!
            .RootElement.GetProperty("code").GetInt32().Should().Be(400);

        var disposition = await client.PutAsJsonAsync($"/api/qc-orders/{qcId}/incoming-result",
            new { acceptedQty = 4m, rejectedQty = 1m, note = "一件外观破损" });
        var dispositionDoc = await disposition.Content.ReadFromJsonAsync<JsonDocument>(Json);
        dispositionDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, dispositionDoc.RootElement.ToString());
        var data = dispositionDoc.RootElement.GetProperty("data");
        data.GetProperty("status").GetString().Should().Be("partially_passed");
        data.GetProperty("acceptedQty").GetDecimal().Should().Be(4m);
        data.GetProperty("rejectedQty").GetDecimal().Should().Be(1m);
        using var noteDoc = JsonDocument.Parse(data.GetProperty("defectJson").GetString()!);
        noteDoc.RootElement.GetProperty("note").GetString().Should().Be("一件外观破损");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var stock = db.Inventories.Where(x => x.WarehouseId == 3 && x.ProductName == "来料检验件"
                && x.LocationId == null).ToList();
            stock.Where(x => x.StockStatus == StockStatuses.Inspect).Sum(x => x.Quantity).Should().Be(0m);
            stock.Where(x => x.StockStatus == StockStatuses.Available).Sum(x => x.Quantity).Should().Be(4m);
            stock.Where(x => x.StockStatus == StockStatuses.Defect).Sum(x => x.Quantity).Should().Be(1m);

            var again = await client.PutAsJsonAsync($"/api/qc-orders/{qcId}/incoming-result",
                new { acceptedQty = 5m, rejectedQty = 0m, note = "" });
            (await again.Content.ReadFromJsonAsync<JsonDocument>(Json))!
                .RootElement.GetProperty("code").GetInt32().Should().Be(400);
        }
    }
}
