using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-04 多币种与汇率：双金额、跨币种换算、缺汇率报错、FIN 过账。</summary>
public class CurrencyTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CurrencyTests(WmsTestFactory factory)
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

    [Fact]
    public async Task Seed_HasRatesAndDualAmounts()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.ExchangeRates.Any(x => x.CurrencyCode == "USD").Should().BeTrue();
        db.CurrencyAmounts.Any(x => x.RefNo == "OUT-DEMO-CB04").Should().BeTrue();
    }

    [Fact]
    public async Task Convert_UsesLatestRateOnOrBeforeDate()
    {
        var (code, data, _) = await Read(await _client.PostAsJsonAsync("/api/currency/convert",
            new { amount = 100m, from = "USD", to = "CNY", rateDate = new DateTime(2026, 6, 1) }));
        code.Should().Be(200);
        data.GetProperty("amount").GetDecimal().Should().BeApproximately(714.2857m, 0.001m);

        var (_, cross, _) = await Read(await _client.PostAsJsonAsync("/api/currency/convert",
            new { amount = 100m, from = "USD", to = "EUR", rateDate = new DateTime(2026, 6, 1) }));
        cross.GetProperty("amount").GetDecimal().Should().BeApproximately(92.8571m, 0.001m);
    }

    [Fact]
    public async Task Convert_MissingRate_ReturnsClearError()
    {
        var (code, _, msg) = await Read(await _client.PostAsJsonAsync("/api/currency/convert",
            new { amount = 10m, from = "XXX", to = "CNY" }));
        code.Should().Be(400);
        msg.Should().Contain("汇率");
    }

    [Fact]
    public async Task UpsertRate_IsIdempotent()
    {
        var payload = new { currencyCode = "JPY", rate = 0.048m, rateDate = new DateTime(2026, 2, 1), source = "test" };
        var (code, _, _) = await Read(await _client.PostAsJsonAsync("/api/currency/rates", payload));
        code.Should().Be(200);
        await _client.PostAsJsonAsync("/api/currency/rates", payload);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.ExchangeRates.Count(x => x.CurrencyCode == "JPY" && x.RateDate == new DateTime(2026, 2, 1)).Should().Be(1);
    }

    [Fact]
    public async Task RecordAmount_StoresBothCurrencies_AndPostsToFin()
    {
        var refNo = $"CB04-{Guid.NewGuid():N}";
        var (code, data, _) = await Read(await _client.PostAsJsonAsync("/api/currency/amounts",
            new { refType = "FEE", refNo, currencyCode = "USD", amount = 50m, rateDate = new DateTime(2026, 3, 1) }));
        code.Should().Be(200);
        data.GetProperty("baseCurrency").GetString().Should().Be("CNY");
        data.GetProperty("baseAmount").GetDecimal().Should().BeApproximately(357.1429m, 0.001m);
        long id = data.GetProperty("amountId").GetInt64();

        var (postCode, posted, _) = await Read(await _client.PutAsJsonAsync($"/api/currency/amounts/{id}/post",
            new { voucherNo = "FIN-CB04-TEST" }));
        postCode.Should().Be(200);
        posted.GetProperty("status").GetString().Should().Be("posted");
        posted.GetProperty("finVoucherNo").GetString().Should().Be("FIN-CB04-TEST");
    }
}
