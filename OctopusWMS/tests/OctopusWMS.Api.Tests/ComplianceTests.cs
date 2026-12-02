using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-26 申报要素完整性与禁限运规则拦截。</summary>
public class ComplianceTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public ComplianceTests(WmsTestFactory factory)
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

    private long AddProfile(string name, bool battery = false)
    {
        // 每个测试类共享工厂，用随机 ID 避免与其它测试冲突。
        var id = Random.Shared.Next(900000, 999999);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.CustomsProducts.Add(new WmsCustomsProduct
        {
            PlmProductId = id, ProductName = name, HsCode = "6104410000",
            DeclareNameZh = "演示商品", DeclareNameEn = "Demo Product",
            OriginCountry = "CN", DeclareValue = 100m, GrossWeight = 0.5m,
            BatteryFlag = battery, UpdatedAt = DateTime.UtcNow,
        });
        db.SaveChanges();
        return id;
    }

    [Fact]
    public async Task Seed_HasComplianceRules()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.ComplianceRules.Any(x => x.RuleCode == "BATTERY-ALL").Should().BeTrue();
        db.ComplianceRules.Any(x => x.RuleCode == "BRAND-DEMO").Should().BeTrue();
    }

    [Fact]
    public async Task DemoProduct_PassesCompliance()
    {
        var (code, data, _) = await Read(await _client.PostAsJsonAsync("/api/compliance/validate",
            new { plmProductId = DemoPlmCatalog.Dress.ProductId, destinationCountry = "DE" }));
        code.Should().Be(200);
        data.GetProperty("allowed").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task BatteryAndBrandRules_BlockShipment()
    {
        var batteryId = AddProfile("Portable Battery Pack", battery: true);
        var (_, battery, _) = await Read(await _client.PostAsJsonAsync("/api/compliance/validate",
            new { plmProductId = batteryId, destinationCountry = "US" }));
        battery.GetProperty("allowed").GetBoolean().Should().BeFalse();
        battery.GetProperty("violations").EnumerateArray().Should().Contain(
            x => x.GetProperty("code").GetString() == "BATTERY-ALL");

        var brandId = AddProfile("NIKE Sports T-Shirt");
        var (_, brand, _) = await Read(await _client.PostAsJsonAsync("/api/compliance/validate",
            new { plmProductId = brandId, destinationCountry = "DE" }));
        brand.GetProperty("allowed").GetBoolean().Should().BeFalse();
        brand.GetProperty("violations").EnumerateArray().Should().Contain(
            x => x.GetProperty("code").GetString() == "BRAND-DEMO");
    }

    [Fact]
    public async Task MissingProfile_IsBlocked()
    {
        var (_, data, _) = await Read(await _client.PostAsJsonAsync("/api/compliance/validate",
            new { plmProductId = 88888888L, destinationCountry = "DE" }));
        data.GetProperty("allowed").GetBoolean().Should().BeFalse();
        data.GetProperty("violations")[0].GetProperty("code").GetString().Should().Be("NO_PROFILE");
    }
}

