using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusFIN.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

public class ArCreditNoteTests : IClassFixture<FinTestFactory>
{
    private readonly HttpClient _client;
    private readonly FinTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public ArCreditNoteTests(FinTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task CreditNote_ReducesReceivable_UsesRemainingForReceipts_AndPostsReversalVoucher()
    {
        var create = await _client.PostAsJsonAsync("/api/webhook/crm/shipment", new
        {
            crmContractId = Random.Shared.NextInt64(8_000_000, 8_999_999),
            customerId = 1L, customerName = "贷项验收客户", amount = 1000m,
        });
        var createDoc = await create.Content.ReadFromJsonAsync<JsonDocument>(Json);
        createDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var invoiceId = createDoc.RootElement.GetProperty("data").GetProperty("invoiceId").GetInt64();

        var credit = await _client.PostAsJsonAsync($"/api/ar/{invoiceId}/credit-notes",
            new { amount = 300m, reason = "质量折让" });
        var creditDoc = await credit.Content.ReadFromJsonAsync<JsonDocument>(Json);
        creditDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, creditDoc.RootElement.ToString());
        var note = creditDoc.RootElement.GetProperty("data");
        note.GetProperty("amount").GetDecimal().Should().Be(300m);
        note.GetProperty("creditNoteNo").GetString().Should().StartWith("CN-");
        var voucherId = note.GetProperty("voucherId").GetInt64();

        var detail = await _client.GetFromJsonAsync<JsonDocument>($"/api/ar/{invoiceId}");
        detail!.RootElement.GetProperty("data").GetProperty("creditedAmount").GetDecimal().Should().Be(300m);
        detail.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("partial");
        var aging = await _client.GetFromJsonAsync<JsonDocument>("/api/ar/aging");
        var agingRow = aging!.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
            .Single(x => x.GetProperty("invoiceId").GetInt64() == invoiceId);
        agingRow.GetProperty("outstanding").GetDecimal().Should().Be(700m);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            var voucher = await db.Vouchers.Include(x => x.Entries).SingleAsync(x => x.VoucherId == voucherId);
            voucher.Status.Should().Be("posted");
            voucher.Source.Should().Be("crm-credit-note");
            voucher.TotalDebit.Should().Be(voucher.TotalCredit).And.Be(300m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "6001" && x.DebitAmount == 300m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "1122" && x.CreditAmount == 300m);
            db.ArCreditNotes.Count(x => x.InvoiceId == invoiceId).Should().Be(1);
        }

        var tooMuch = await _client.PostAsJsonAsync($"/api/ar/{invoiceId}/credit-notes",
            new { amount = 800m, reason = "超额折让" });
        (await tooMuch.Content.ReadFromJsonAsync<JsonDocument>(Json))!.RootElement.GetProperty("code").GetInt32()
            .Should().Be(400);
        var receipt = await _client.PostAsJsonAsync($"/api/ar/{invoiceId}/receipt",
            new { amount = 700m, paymentMethod = "bank", bankReference = $"AR-CN-{Guid.NewGuid():N}" });
        (await receipt.Content.ReadFromJsonAsync<JsonDocument>(Json))!.RootElement.GetProperty("code").GetInt32()
            .Should().Be(200);
        var closed = await _client.GetFromJsonAsync<JsonDocument>($"/api/ar/{invoiceId}");
        closed!.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("closed");
        var notes = await _client.GetFromJsonAsync<JsonDocument>($"/api/ar/{invoiceId}/credit-notes");
        notes!.RootElement.GetProperty("data").GetArrayLength().Should().Be(1);
    }
}
