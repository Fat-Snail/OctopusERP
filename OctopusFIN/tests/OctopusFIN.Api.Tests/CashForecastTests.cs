using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OctopusFIN.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

public class CashForecastTests : IClassFixture<FinTestFactory>
{
    private readonly HttpClient _client;
    private readonly FinTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CashForecastTests(FinTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task Forecast_PlacesNewReceivableAndPayableOnDueDates_AndRollsCash()
    {
        var asOf = new DateTime(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var baseline = await _client.GetFromJsonAsync<JsonDocument>(
            $"/api/cash-forecast?asOf={asOf:yyyy-MM-dd}&days=5");
        var before = baseline!.RootElement.GetProperty("data");
        var beforeIn = before.GetProperty("totalInflow").GetDecimal();
        var beforeOut = before.GetProperty("totalOutflow").GetDecimal();
        var beforeEnd = before.GetProperty("endingCash").GetDecimal();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            db.ArInvoices.Add(new FinArInvoice
            {
                InvoiceNo = $"AR-CF-{Guid.NewGuid():N}", CustomerName = "现金预测客户",
                Amount = 1000m, ReceivedAmount = 0m, Currency = "CNY", Status = "open",
                InvoiceDate = asOf.AddDays(-1), DueDate = asOf.AddDays(2), CreatedAt = asOf.AddDays(-1),
            });
            db.ApInvoices.Add(new FinApInvoice
            {
                InvoiceNo = $"AP-CF-{Guid.NewGuid():N}", SupplierName = "现金预测供应商",
                Amount = 400m, PaidAmount = 0m, Currency = "CNY", Status = "open",
                InvoiceDate = asOf.AddDays(-1), DueDate = asOf.AddDays(4), CreatedAt = asOf.AddDays(-1),
            });
            await db.SaveChangesAsync();
        }

        var resp = await _client.GetFromJsonAsync<JsonDocument>(
            $"/api/cash-forecast?asOf={asOf:yyyy-MM-dd}&days=5");
        var data = resp!.RootElement.GetProperty("data");
        data.GetProperty("totalInflow").GetDecimal().Should().Be(beforeIn + 1000m);
        data.GetProperty("totalOutflow").GetDecimal().Should().Be(beforeOut + 400m);
        data.GetProperty("endingCash").GetDecimal().Should().Be(beforeEnd + 600m);
        var daily = data.GetProperty("daily").EnumerateArray().ToList();
        daily.Should().HaveCount(5);
        daily[2].GetProperty("date").GetDateTime().Date.Should().Be(asOf.AddDays(2).Date);
        daily[4].GetProperty("date").GetDateTime().Date.Should().Be(asOf.AddDays(4).Date);
        daily[0].GetProperty("openingCash").GetDecimal().Should().Be(data.GetProperty("openingCash").GetDecimal());
        daily[^1].GetProperty("closingCash").GetDecimal().Should().Be(data.GetProperty("endingCash").GetDecimal());
        foreach (var day in daily)
        {
            day.GetProperty("closingCash").GetDecimal().Should().Be(
                day.GetProperty("openingCash").GetDecimal() + day.GetProperty("expectedInflow").GetDecimal()
                - day.GetProperty("expectedOutflow").GetDecimal());
        }
        daily.Sum(x => x.GetProperty("expectedInflow").GetDecimal()).Should().Be(data.GetProperty("totalInflow").GetDecimal());
        daily.Min(x => x.GetProperty("closingCash").GetDecimal()).Should().Be(data.GetProperty("lowestCash").GetDecimal());
    }
}
