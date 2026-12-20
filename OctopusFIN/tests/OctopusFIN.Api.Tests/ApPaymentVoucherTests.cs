using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusFIN.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

public class ApPaymentVoucherTests : IClassFixture<FinTestFactory>
{
    private readonly HttpClient _client;
    private readonly FinTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public ApPaymentVoucherTests(FinTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task PartialPayment_CreatesPostedBankVoucher_AndCannotOverpay()
    {
        var poId = Random.Shared.NextInt64(9_000_000, 9_999_999);
        var apResp = await _client.PostAsJsonAsync("/api/webhook/mes/purchase-received",
            new { mesPurchaseOrderId = poId, supplierId = 1L, supplierName = "付款凭证供应商", amount = 1000m });
        var apDoc = await apResp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        apDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var invoiceId = apDoc.RootElement.GetProperty("data").GetProperty("invoiceId").GetInt64();

        var payResp = await _client.PostAsJsonAsync($"/api/ap/{invoiceId}/payment",
            new { amount = 300m, paymentMethod = "bank", bankReference = $"APAY-{Guid.NewGuid():N}" });
        var payDoc = await payResp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        payDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, payDoc.RootElement.ToString());
        var paymentId = payDoc.RootElement.GetProperty("data").GetProperty("paymentId").GetInt64();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            var payment = await db.ApPayments.SingleAsync(x => x.PaymentId == paymentId);
            payment.VoucherId.Should().NotBeNull();
            var voucher = await db.Vouchers.Include(x => x.Entries)
                .SingleAsync(x => x.VoucherId == payment.VoucherId);
            voucher.Status.Should().Be("posted");
            voucher.Source.Should().Be("mes-ap-payment");
            voucher.SourceRef.Should().Be(payment.PaymentNo);
            voucher.Entries.Should().Contain(x => x.AccountCode == "2202" && x.DebitAmount == 300m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "1002" && x.CreditAmount == 300m);
            var invoice = await db.ApInvoices.SingleAsync(x => x.InvoiceId == invoiceId);
            invoice.PaidAmount.Should().Be(300m);
            invoice.Status.Should().Be("partial");
        }

        var over = await _client.PostAsJsonAsync($"/api/ap/{invoiceId}/payment",
            new { amount = 800m, paymentMethod = "bank", bankReference = "OVER" });
        (await over.Content.ReadFromJsonAsync<JsonDocument>(Json))!
            .RootElement.GetProperty("code").GetInt32().Should().Be(400);
        using var scope2 = _factory.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<FinDbContext>();
        (await db2.ApPayments.CountAsync(x => x.InvoiceId == invoiceId)).Should().Be(1);
        (await db2.Vouchers.CountAsync(x => x.Source == "mes-ap-payment"
            && x.Entries.Any(e => e.VoucherId == x.VoucherId && e.AccountCode == "2202"))).Should().BeGreaterThan(0);
    }
}
