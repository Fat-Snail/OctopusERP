using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

public class CurrencyPostingFailureTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task PostToFin_WhenFinRejects_DoesNotMarkAmountPosted()
    {
        using var baseFactory = new WmsTestFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Webhooks:FinBaseUrl"] = "http://fin.fail" })));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var refNo = $"POST-FAIL-{Guid.NewGuid():N}";
        var record = await client.PostAsJsonAsync("/api/currency/amounts", new
        {
            refType = "FEE", refNo, currencyCode = "USD", amount = 50m, rateDate = new DateTime(2026, 3, 1),
        });
        var recordDoc = await record.Content.ReadFromJsonAsync<JsonDocument>(Json);
        recordDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var amountId = recordDoc.RootElement.GetProperty("data").GetProperty("amountId").GetInt64();

        var post = await client.PutAsJsonAsync($"/api/currency/amounts/{amountId}/post",
            new { voucherNo = "FIN-NOT-CONFIRMED" });
        var postDoc = await post.Content.ReadFromJsonAsync<JsonDocument>(Json);
        postDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var amount = await db.CurrencyAmounts.SingleAsync(x => x.AmountId == amountId);
        amount.Status.Should().Be("draft");
        amount.FinVoucherNo.Should().BeNull();
    }
}
