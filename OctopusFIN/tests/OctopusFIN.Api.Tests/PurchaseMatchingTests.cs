using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusFIN.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

/// <summary>三单匹配：采购单行快照 + WMS 实收 + 供应商发票，一致才产生 AP；差异不得入账。</summary>
public class PurchaseMatchingTests : IClassFixture<FinTestFactory>
{
    private readonly HttpClient _client;
    private readonly FinTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public PurchaseMatchingTests(FinTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task RecordReceipt(long poId, decimal priceA = 500m, decimal priceB = 50m,
        decimal receivedA = 2m, decimal receivedB = 5m)
    {
        var resp = await _client.PostAsJsonAsync("/api/webhook/mes/purchase-received", new
        {
            mesPurchaseOrderId = poId,
            supplierId = 17L,
            supplierName = "三单匹配供应商",
            amount = 1250m,
            items = new[]
            {
                new { mesPurchaseItemId = 101L, productName = "采购件A", orderedQty = 2m, receivedQty = receivedA, unitPrice = priceA },
                new { mesPurchaseItemId = 102L, productName = "采购件B", orderedQty = 5m, receivedQty = receivedB, unitPrice = priceB },
            },
        });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, doc.RootElement.ToString());
    }

    [Fact]
    public async Task MatchedInvoice_CreatesApInvoiceAndVoucher_ButReceiptAloneDoesNot()
    {
        var poId = Random.Shared.NextInt64(8_000_000, 8_999_999);
        await RecordReceipt(poId);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            db.GoodsReceipts.Should().ContainSingle(x => x.MesPurchaseOrderId == poId);
            db.ApInvoices.Any(x => x.MesPurchaseOrderId == poId).Should().BeFalse(
                "登记收货后、供应商发票匹配前不得提前确认应付");
        }

        var invoiceNo = $"SI-{Guid.NewGuid():N}";
        var submitted = await _client.PostAsJsonAsync("/api/ap/supplier-invoices", new
        {
            invoiceNo, mesPurchaseOrderId = poId, supplierId = 17L, supplierName = "三单匹配供应商",
            items = new[]
            {
                new { mesPurchaseItemId = 101L, description = "采购件A", quantity = 2m, unitPrice = 500m },
                new { mesPurchaseItemId = 102L, description = "采购件B", quantity = 5m, unitPrice = 50m },
            },
        });
        var doc = await submitted.Content.ReadFromJsonAsync<JsonDocument>(Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, doc.RootElement.ToString());
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("status").GetString().Should().Be("matched");
        data.GetProperty("totalAmount").GetDecimal().Should().Be(1250m);
        var apInvoiceId = data.GetProperty("apInvoiceId").GetInt64();
        apInvoiceId.Should().BeGreaterThan(0);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            var invoice = await db.ApInvoices.FirstAsync(x => x.InvoiceId == apInvoiceId);
            invoice.Amount.Should().Be(1250m);
            invoice.MesPurchaseOrderId.Should().Be(poId);
            var voucher = await db.Vouchers.Include(x => x.Entries).FirstAsync(x => x.VoucherId == invoice.VoucherId);
            voucher.Source.Should().Be("supplier-invoice");
            voucher.Entries.Should().Contain(x => x.AccountCode == "1405");
            voucher.Entries.Should().Contain(x => x.AccountCode == "2202");
        }
    }

    [Fact]
    public async Task ExceptionInvoice_DoesNotCreateAp_AndCanBeQueried()
    {
        var poId = Random.Shared.NextInt64(8_000_000, 8_999_999);
        await RecordReceipt(poId);
        var invoiceNo = $"SI-BAD-{Guid.NewGuid():N}";
        var resp = await _client.PostAsJsonAsync("/api/ap/supplier-invoices", new
        {
            invoiceNo, mesPurchaseOrderId = poId, supplierId = 17L, supplierName = "三单匹配供应商",
            items = new[]
            {
                new { mesPurchaseItemId = 101L, description = "采购件A", quantity = 3m, unitPrice = 510m },
                new { mesPurchaseItemId = 999L, description = "不存在", quantity = 1m, unitPrice = 1m },
            },
        });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("status").GetString().Should().Be("exception");
        data.GetProperty("apInvoiceId").ValueKind.Should().Be(JsonValueKind.Null);
        var issues = data.GetProperty("matchResultJson").GetString();
        issues.Should().Contain("qty_over_receipt").And.Contain("qty_over_order")
            .And.Contain("price_variance").And.Contain("no_receipt");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
        db.ApInvoices.Any(x => x.MesPurchaseOrderId == poId).Should().BeFalse();
        var invoiceId = data.GetProperty("supplierInvoiceId").GetInt64();
        var detail = await _client.GetFromJsonAsync<JsonDocument>($"/api/ap/supplier-invoices/{invoiceId}");
        detail!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        detail.RootElement.GetProperty("data").GetProperty("items").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public async Task DuplicateSupplierInvoiceNumber_IsIdempotent()
    {
        var poId = Random.Shared.NextInt64(8_000_000, 8_999_999);
        await RecordReceipt(poId);
        var invoiceNo = $"SI-DUP-{Guid.NewGuid():N}";
        object body = new
        {
            invoiceNo, mesPurchaseOrderId = poId, supplierId = 17L, supplierName = "三单匹配供应商",
            items = new[]
            {
                new { mesPurchaseItemId = 101L, description = "采购件A", quantity = 2m, unitPrice = 500m },
                new { mesPurchaseItemId = 102L, description = "采购件B", quantity = 5m, unitPrice = 50m },
            },
        };
        var first = await (await _client.PostAsJsonAsync("/api/ap/supplier-invoices", body))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        var firstId = first!.RootElement.GetProperty("data").GetProperty("supplierInvoiceId").GetInt64();
        var second = await (await _client.PostAsJsonAsync("/api/ap/supplier-invoices", body))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        second!.RootElement.GetProperty("data").GetProperty("supplierInvoiceId").GetInt64().Should().Be(firstId);
        second.RootElement.GetProperty("data").GetProperty("apInvoiceId").GetInt64().Should().Be(
            first.RootElement.GetProperty("data").GetProperty("apInvoiceId").GetInt64());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
        db.SupplierInvoices.Count(x => x.InvoiceNo == invoiceNo).Should().Be(1);
        db.ApInvoices.Count(x => x.MesPurchaseOrderId == poId).Should().Be(1);
    }

    [Fact]
    public async Task PartialReceiptsAccumulate_AndExceptionInvoiceCanBeRematched()
    {
        var poId = Random.Shared.NextInt64(8_000_000, 8_999_999);
        await RecordReceipt(poId, receivedA: 1m, receivedB: 0m);
        var invoiceNo = $"SI-REM-{Guid.NewGuid():N}";
        var submitted = await _client.PostAsJsonAsync("/api/ap/supplier-invoices", new
        {
            invoiceNo, mesPurchaseOrderId = poId, supplierId = 17L, supplierName = "三单匹配供应商",
            items = new[]
            {
                new { mesPurchaseItemId = 101L, description = "采购件A", quantity = 2m, unitPrice = 500m },
                new { mesPurchaseItemId = 102L, description = "采购件B", quantity = 5m, unitPrice = 50m },
            },
        });
        var first = await submitted.Content.ReadFromJsonAsync<JsonDocument>(Json);
        first!.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("exception");
        var invoiceId = first.RootElement.GetProperty("data").GetProperty("supplierInvoiceId").GetInt64();

        // 第二批到货后快照更新，但旧批次乱序到达不能把累计实收改回更小值。
        await RecordReceipt(poId, receivedA: 2m, receivedB: 5m);
        await RecordReceipt(poId, receivedA: 1m, receivedB: 0m);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            db.GoodsReceipts.Count(x => x.MesPurchaseOrderId == poId).Should().Be(1);
            var gr = await db.GoodsReceipts.Include(x => x.Items)
                .SingleAsync(x => x.MesPurchaseOrderId == poId);
            gr.Items.Sum(x => x.ReceivedQty).Should().Be(7m);
        }

        var rematch = await _client.PostAsync($"/api/ap/supplier-invoices/{invoiceId}/rematch", null);
        var rematchDoc = await rematch.Content.ReadFromJsonAsync<JsonDocument>(Json);
        rematchDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, rematchDoc.RootElement.ToString());
        rematchDoc.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("matched");
        rematchDoc.RootElement.GetProperty("data").GetProperty("apInvoiceId").GetInt64().Should().BeGreaterThan(0);

        var again = await (await _client.PostAsync($"/api/ap/supplier-invoices/{invoiceId}/rematch", null))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        again!.RootElement.GetProperty("data").GetProperty("apInvoiceId").GetInt64()
            .Should().Be(rematchDoc.RootElement.GetProperty("data").GetProperty("apInvoiceId").GetInt64());
        using var finalScope = _factory.Services.CreateScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<FinDbContext>();
        (await finalDb.ApInvoices.CountAsync(x => x.MesPurchaseOrderId == poId)).Should().Be(1);
    }

    [Fact]
    public async Task ExceptionInvoice_RequiresReasonForApproval_AndApprovalIsAudited()
    {
        var poId = Random.Shared.NextInt64(8_000_000, 8_999_999);
        await RecordReceipt(poId);
        var created = await _client.PostAsJsonAsync("/api/ap/supplier-invoices", new
        {
            invoiceNo = $"SI-EXC-{Guid.NewGuid():N}", mesPurchaseOrderId = poId,
            supplierId = 17L, supplierName = "三单匹配供应商",
            items = new[]
            {
                new { mesPurchaseItemId = 101L, description = "采购件A", quantity = 2m, unitPrice = 510m },
            },
        });
        var createdDoc = await created.Content.ReadFromJsonAsync<JsonDocument>(Json);
        createdDoc!.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("exception");
        var id = createdDoc.RootElement.GetProperty("data").GetProperty("supplierInvoiceId").GetInt64();

        var noReason = await _client.PostAsJsonAsync($"/api/ap/supplier-invoices/{id}/approve-exception",
            new { reason = "" });
        (await noReason.Content.ReadFromJsonAsync<JsonDocument>(Json))!
            .RootElement.GetProperty("code").GetInt32().Should().Be(400);

        var approved = await _client.PostAsJsonAsync($"/api/ap/supplier-invoices/{id}/approve-exception",
            new { reason = "供应商已确认涨价，采购经理例外批准" });
        var approvedDoc = await approved.Content.ReadFromJsonAsync<JsonDocument>(Json);
        approvedDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, approvedDoc.RootElement.ToString());
        var data = approvedDoc.RootElement.GetProperty("data");
        data.GetProperty("status").GetString().Should().Be("approved_exception");
        data.GetProperty("exceptionReason").GetString().Should().Contain("例外批准");
        data.GetProperty("apInvoiceId").GetInt64().Should().BeGreaterThan(0);
        data.GetProperty("matchResultJson").GetString().Should().Contain("price_variance");
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
        var stored = await db.SupplierInvoices.SingleAsync(x => x.SupplierInvoiceId == id);
        stored.ExceptionApprovedAt.Should().NotBeNull();
        stored.ExceptionApprovedBy.Should().BeGreaterThan(0);
        db.ApInvoices.Count(x => x.MesPurchaseOrderId == poId).Should().Be(1);
    }
}
