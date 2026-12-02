using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-06 计量与材积换算：单位互转、材积重、计费重取大、按商品档案计算。</summary>
public class MeasurementTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public MeasurementTests(WmsTestFactory factory)
        => _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<(int Code, JsonElement Data, string Msg)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"),
            doc.RootElement.GetProperty("msg").GetString() ?? "");
    }

    [Fact]
    public async Task Convert_KgToG_And_LbToKg()
    {
        var (code, data, _) = await Read(await _client.GetAsync("/api/measurement/convert?value=1.5&from=kg&to=g"));
        code.Should().Be(200);
        data.GetProperty("converted").GetDecimal().Should().Be(1500m);

        var (code2, data2, _) = await Read(await _client.GetAsync("/api/measurement/convert?value=1&from=lb&to=kg"));
        code2.Should().Be(200);
        data2.GetProperty("converted").GetDecimal().Should().BeApproximately(0.45359237m, 0.000001m);
    }

    [Fact]
    public async Task Convert_RejectsCrossCategoryUnits()
    {
        var (code, _, msg) = await Read(await _client.GetAsync("/api/measurement/convert?value=1&from=kg&to=cm"));
        code.Should().Be(400);
        msg.Should().Contain("类别不一致");
    }

    [Fact]
    public async Task Chargeable_TakesMaxOfActualAndVolumetric()
    {
        var (code, data, _) = await Read(await _client.PostAsJsonAsync("/api/measurement/chargeable",
            new { actualWeightKg = 5m, lengthCm = 60m, widthCm = 40m, heightCm = 30m }));
        code.Should().Be(200);
        data.GetProperty("volumetricWeightKg").GetDecimal().Should().Be(12m);
        data.GetProperty("chargeableWeightKg").GetDecimal().Should().Be(12m);

        var (_, actualHeavy, _) = await Read(await _client.PostAsJsonAsync("/api/measurement/chargeable",
            new { actualWeightKg = 20m, lengthCm = 60m, widthCm = 40m, heightCm = 30m }));
        actualHeavy.GetProperty("chargeableWeightKg").GetDecimal().Should().Be(20m);
    }

    [Fact]
    public async Task Chargeable_RejectsNegativeDimensions()
    {
        var (code, _, msg) = await Read(await _client.PostAsJsonAsync("/api/measurement/chargeable",
            new { actualWeightKg = 1m, lengthCm = -1m, widthCm = 10m, heightCm = 10m }));
        code.Should().Be(400);
        msg.Should().Contain("不能为负数");
    }

    [Fact]
    public async Task Product_UsesCustomsArchiveDimensions()
    {
        var (code, data, _) = await Read(await _client.GetAsync($"/api/measurement/products/{DemoPlmCatalog.Dress.ProductId}"));
        code.Should().Be(200);
        data.GetProperty("plmProductId").GetInt64().Should().Be(DemoPlmCatalog.Dress.ProductId);
        data.GetProperty("divisor").GetDecimal().Should().Be(6000m);
        data.GetProperty("chargeableWeightKg").GetDecimal().Should().BeGreaterThan(0);
    }
}
