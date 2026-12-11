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

    [Fact]
    public async Task QuoteOutbound_MultiLine_UsesEachHsAndMultipliesQuantity()
    {
        // FIX-01 回归：多商品订单必须逐行按各自 HS 匹配税率，且申报价乘数量。
        // 原实现只用首个商品 HS、且漏乘数量，导致税费系统性偏低。
        // Tshirt HS 6109100000 在 DE 无税率，插入独立 5% duty（无 vat），验证按各自 HS 匹配
        var secondHs = DemoPlmCatalog.Tshirt.HsCode;
        long outboundId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var from = new DateTime(2026, 1, 1);
            if (!db.TaxRates.Any(x => x.CountryCode == "DE" && x.HsCode == secondHs && x.TaxType == "duty" && x.EffectiveFrom == from))
                db.TaxRates.Add(new WmsTaxRate
                {
                    CountryCode = "DE", HsCode = secondHs, TaxType = "duty", Rate = 0.05m,
                    MinValue = 0m, Currency = "USD", EffectiveFrom = from, CreatedAt = DateTime.UtcNow,
                });
            db.SaveChanges();

            var order = new WmsOutboundOrder
            {
                OutboundType = "sales", WarehouseId = db.Warehouses.First(x => x.WarehouseCode == "WH-CN-NINGBO").WarehouseId,
                StockType = "bonded", Status = "pending", DestinationCountry = "DE", CurrencyCode = "USD",
                CreatedBy = 1, CreatedAt = DateTime.UtcNow,
                Items = new List<WmsOutboundItem>
                {
                    // Dress: HS 6104410000, 单件 299, 数量 2 → 申报价值 598
                    new() { PlmProductId = DemoPlmCatalog.Dress.ProductId,
                        ProductName = DemoPlmCatalog.Dress.ProductName, RequestedQty = 2 },
                    // Tshirt: HS 6109100000, 单件 89, 数量 3 → 申报价值 267
                    new() { PlmProductId = DemoPlmCatalog.Tshirt.ProductId,
                        ProductName = DemoPlmCatalog.Tshirt.ProductName, RequestedQty = 3 },
                },
            };
            db.OutboundOrders.Add(order);
            db.SaveChanges();
            outboundId = order.OutboundId;
        }

        var (code, data, msg) = await Read(await _client.PostAsJsonAsync($"/api/tax/quote/outbound/{outboundId}", new { }));
        code.Should().Be(200, msg);

        // 逐行：Dress duty = 598 × 12% = 71.76；Tshirt duty = 267 × 5% = 13.35 → 合计 85.11
        data.GetProperty("dutyAmount").GetDecimal().Should().BeApproximately(85.11m, 0.001m);
        // VAT 仅 DE/Dress 有 19%，基数 = 598 + 71.76 = 669.76 → 127.2544；Tshirt 无 vat 税率
        data.GetProperty("vatAmount").GetDecimal().Should().BeApproximately(127.2544m, 0.001m);
        data.GetProperty("declareValue").GetDecimal().Should().Be(865m, "申报价值应为 598 + 267");
        data.GetProperty("totalTax").GetDecimal().Should().BeApproximately(212.3644m, 0.001m);

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var saved = verifyDb.OutboundOrders.Find(outboundId)!;
        saved.EstimatedTaxAmount.Should().BeApproximately(212.3644m, 0.001m);
    }
}
