using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-25 关税/增值税：起征点、DDP/DDU 差异、写入出库单预估。</summary>
public class TaxTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public TaxTests(WmsTestFactory factory)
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

    private static object Quote(string country, string hs, decimal value, string incoterm)
        => new { destinationCountry = country, hsCode = hs, declareValue = value, currency = "USD", incoterm };

    [Fact]
    public async Task Seed_HasTaxRates()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.TaxRates.Count().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task DdpQuote_IncludesDutyAndVat()
    {
        var (code, data, _) = await Read(await _client.PostAsJsonAsync("/api/tax/quote",
            Quote("DE", DemoPlmCatalog.Dress.HsCode, 100m, "DDP")));
        code.Should().Be(200);
        data.GetProperty("dutyAmount").GetDecimal().Should().Be(12m);
        data.GetProperty("vatAmount").GetDecimal().Should().BeApproximately(21.28m, 0.001m);
        data.GetProperty("totalTax").GetDecimal().Should().BeApproximately(33.28m, 0.001m);
        data.GetProperty("baseCurrency").GetString().Should().Be("CNY");
    }

    [Fact]
    public async Task DduQuote_ExcludesVat()
    {
        var (_, data, _) = await Read(await _client.PostAsJsonAsync("/api/tax/quote",
            Quote("DE", DemoPlmCatalog.Dress.HsCode, 100m, "DDU")));
        data.GetProperty("dutyAmount").GetDecimal().Should().Be(12m);
        data.GetProperty("vatAmount").GetDecimal().Should().Be(0m);
        data.GetProperty("totalTax").GetDecimal().Should().Be(12m);
    }

    [Fact]
    public async Task DeMinimis_AndTaxedAboveThreshold()
    {
        var (_, below, _) = await Read(await _client.PostAsJsonAsync("/api/tax/quote",
            Quote("US", DemoPlmCatalog.Tshirt.HsCode, 100m, "DDP")));
        below.GetProperty("totalTax").GetDecimal().Should().Be(0m);

        var (_, above, _) = await Read(await _client.PostAsJsonAsync("/api/tax/quote",
            Quote("US", DemoPlmCatalog.Tshirt.HsCode, 1000m, "DDP")));
        above.GetProperty("dutyAmount").GetDecimal().Should().Be(160m);
        above.GetProperty("vatAmount").GetDecimal().Should().BeApproximately(81.2m, 0.001m);
    }

    [Fact]
    public async Task Quote_MissingCountryRate_IsRejected()
    {
        var (code, _, msg) = await Read(await _client.PostAsJsonAsync("/api/tax/quote",
            Quote("ZZ", DemoPlmCatalog.Dress.HsCode, 100m, "DDP")));
        code.Should().Be(400);
        msg.Should().Contain("税率");
    }

    [Fact]
    public async Task QuoteOutbound_WritesEstimateToOrder()
    {
        long outboundId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var order = new WmsOutboundOrder
            {
                OutboundType = "sales", WarehouseId = db.Warehouses.First(x => x.WarehouseCode == "WH-CN-NINGBO").WarehouseId,
                StockType = "bonded", Status = "shipped", DestinationCountry = "DE", CurrencyCode = "USD",
                CreatedBy = 1, CreatedAt = DateTime.UtcNow,
                Items = new List<WmsOutboundItem>
                {
                    new() { PlmProductId = DemoPlmCatalog.Dress.ProductId,
                        ProductName = DemoPlmCatalog.Dress.ProductName, RequestedQty = 1, ShippedQty = 1 },
                },
            };
            db.OutboundOrders.Add(order);
            db.SaveChanges();
            outboundId = order.OutboundId;
        }
        var (code, data, _) = await Read(await _client.PostAsJsonAsync($"/api/tax/quote/outbound/{outboundId}", new { }));
        code.Should().Be(200);
        data.GetProperty("totalTax").GetDecimal().Should().BeGreaterThan(0);

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var saved = verifyDb.OutboundOrders.Find(outboundId)!;
        saved.EstimatedTaxAmount.Should().BeGreaterThan(0);
        saved.TaxQuoteJson.Should().Contain("DutyAmount");
    }
}
