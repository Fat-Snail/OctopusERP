using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusFIN.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

public class SalesRefundTests : IClassFixture<FinTestFactory>
{
    private readonly HttpClient _client;
    private readonly FinTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public SalesRefundTests(FinTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task OmsRefundCompleted_PostsRevenueReversalOnce_AndVoucherIsBalanced()
    {
        var afterSaleNo = $"AS-FIN-{Guid.NewGuid():N}";
        var body = new { afterSaleNo, orderNo = "OMS-REF-TEST", amount = 88.5m, refundType = "refund" };
        var first = await _client.PostAsJsonAsync("/api/webhook/oms/refund-completed", body);
        var firstDoc = await first.Content.ReadFromJsonAsync<JsonDocument>(Json);
        firstDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, firstDoc.RootElement.ToString());
        var data = firstDoc.RootElement.GetProperty("data");
        data.GetProperty("status").GetString().Should().Be("posted");
        data.GetProperty("voucherNo").GetString().Should().StartWith("V-");
        var refundId = data.GetProperty("refundId").GetInt64();
        var voucherId = data.GetProperty("voucherId").GetInt64();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            var voucher = await db.Vouchers.Include(x => x.Entries).SingleAsync(x => x.VoucherId == voucherId);
            voucher.Status.Should().Be("posted");
            voucher.Source.Should().Be("oms-refund");
            voucher.SourceRef.Should().Be(afterSaleNo);
            voucher.Entries.Should().Contain(x => x.AccountCode == "6001" && x.DebitAmount == 88.5m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "1002" && x.CreditAmount == 88.5m);
        }

        var second = await (await _client.PostAsJsonAsync("/api/webhook/oms/refund-completed", body))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        second!.RootElement.GetProperty("data").GetProperty("refundId").GetInt64().Should().Be(refundId);
        second.RootElement.GetProperty("data").GetProperty("voucherNo").GetString()
            .Should().Be(data.GetProperty("voucherNo").GetString());
        using var scope2 = _factory.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<FinDbContext>();
        db2.SalesRefunds.Count(x => x.AfterSaleNo == afterSaleNo).Should().Be(1);
        db2.Vouchers.Count(x => x.Source == "oms-refund" && x.SourceRef == afterSaleNo).Should().Be(1);
    }

    [Fact]
    public async Task OmsRefund_LinkedToCrmContract_CreditsInvoiceThenSettlesBankOnce()
    {
        var contractId = Random.Shared.NextInt64(7_000_000, 7_999_999);
        var create = await _client.PostAsJsonAsync("/api/webhook/crm/shipment", new
        {
            crmContractId = contractId, customerId = 1L, customerName = "自动贷项客户", amount = 1000m,
        });
        var invoiceId = (await create.Content.ReadFromJsonAsync<JsonDocument>(Json))!
            .RootElement.GetProperty("data").GetProperty("invoiceId").GetInt64();
        var afterSaleNo = $"AS-LINK-{Guid.NewGuid():N}";
        var body = new { afterSaleNo, orderNo = "OMS-LINKED", amount = 300m, refundType = "return", crmContractId = contractId };
        var first = await _client.PostAsJsonAsync("/api/webhook/oms/refund-completed", body);
        var firstDoc = await first.Content.ReadFromJsonAsync<JsonDocument>(Json);
        firstDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, firstDoc.RootElement.ToString());
        var settlementVoucherId = firstDoc.RootElement.GetProperty("data").GetProperty("voucherId").GetInt64();
        var settlementNo = firstDoc.RootElement.GetProperty("data").GetProperty("voucherNo").GetString();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            var invoice = await db.ArInvoices.SingleAsync(x => x.InvoiceId == invoiceId);
            invoice.CreditedAmount.Should().Be(300m);
            invoice.Status.Should().Be("partial");
            var note = await db.ArCreditNotes.SingleAsync(x => x.AfterSaleNo == afterSaleNo);
            note.InvoiceId.Should().Be(invoiceId);
            note.Amount.Should().Be(300m);
            var creditVoucher = await db.Vouchers.Include(x => x.Entries)
                .SingleAsync(x => x.VoucherId == note.VoucherId);
            creditVoucher.Source.Should().Be("crm-credit-note");
            creditVoucher.Entries.Should().Contain(x => x.AccountCode == "6001" && x.DebitAmount == 300m);
            creditVoucher.Entries.Should().Contain(x => x.AccountCode == "1122" && x.CreditAmount == 300m);
            var settlement = await db.Vouchers.Include(x => x.Entries)
                .SingleAsync(x => x.VoucherId == settlementVoucherId);
            settlement.Source.Should().Be("oms-refund-settlement");
            settlement.VoucherNo.Should().Be(settlementNo);
            settlement.Entries.Should().Contain(x => x.AccountCode == "1122" && x.DebitAmount == 300m);
            settlement.Entries.Should().Contain(x => x.AccountCode == "1002" && x.CreditAmount == 300m);
            db.SalesRefunds.Count(x => x.AfterSaleNo == afterSaleNo).Should().Be(1);
            db.ArCreditNotes.Count(x => x.AfterSaleNo == afterSaleNo).Should().Be(1);
        }

        var second = await (await _client.PostAsJsonAsync("/api/webhook/oms/refund-completed", body))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        second!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        second.RootElement.GetProperty("data").GetProperty("voucherId").GetInt64().Should().Be(settlementVoucherId);
        using var verify = _factory.Services.CreateScope();
        var db2 = verify.ServiceProvider.GetRequiredService<FinDbContext>();
        db2.ArCreditNotes.Count(x => x.AfterSaleNo == afterSaleNo).Should().Be(1);
        db2.SalesRefunds.Count(x => x.AfterSaleNo == afterSaleNo).Should().Be(1);
        db2.Vouchers.Count(x => x.Source == "oms-refund-settlement" && x.SourceRef == afterSaleNo).Should().Be(1);
    }
}
