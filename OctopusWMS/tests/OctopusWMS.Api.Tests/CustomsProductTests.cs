using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-02 商品跨境档案测试：CRUD + HS Code 校验拦截。</summary>
public class CustomsProductTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public CustomsProductTests(WmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task GetList_ReturnsSeededCustomsProfiles()
    {
        var resp = await _client.GetAsync("/api/customs-products");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().HaveCountGreaterThanOrEqualTo(2);
        rows.First(x => x.GetProperty("plmProductId").GetInt64() == 1)
            .GetProperty("hsCode").GetString().Should().Be("8517130000");
    }

    [Fact]
    public async Task GetByProduct_ReturnsProfile()
    {
        var resp = await _client.GetAsync("/api/customs-products/by-product/1");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("data").GetProperty("declareNameEn").GetString().Should().Be("Smartphone");
    }

    [Fact]
    public async Task Validate_WithCompleteProfile_ReturnsValid()
    {
        var resp = await _client.PostAsJsonAsync("/api/customs-products/validate", new { plmProductIds = new long[] { 1, 2 } });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var data = doc!.RootElement.GetProperty("data");
        data.GetProperty("valid").GetBoolean().Should().BeTrue();
        data.GetProperty("errors").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Validate_WithoutProfile_ReturnsErrors()
    {
        // 商品 3 未建跨境档案，必须被拦截
        var resp = await _client.PostAsJsonAsync("/api/customs-products/validate", new { plmProductIds = new long[] { 3, 999 } });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var data = doc!.RootElement.GetProperty("data");
        data.GetProperty("valid").GetBoolean().Should().BeFalse();
        var errors = data.GetProperty("errors").EnumerateArray().Select(x => x.GetString()).ToList();
        errors.Should().Contain(e => e!.Contains("缺少跨境申报档案"));
    }

    [Fact]
    public async Task Upsert_NewProfile_ThenValidatePasses()
    {
        var payload = new
        {
            plmProductId = 999L, productName = "跨境测试品", hsCode = "8517130000",
            declareNameZh = "智能手机", declareNameEn = "Smartphone", originCountry = "CN",
            declareValue = 100m, grossWeight = 1m, netWeight = 0.9m,
            batteryFlag = false, hazardousFlag = false,
        };
        var resp = await _client.PutAsJsonAsync("/api/customs-products", payload);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);

        var validate = await _client.PostAsJsonAsync("/api/customs-products/validate", new { plmProductIds = new long[] { 999 } });
        var vdoc = await validate.Content.ReadFromJsonAsync<JsonDocument>(_json);
        vdoc!.RootElement.GetProperty("data").GetProperty("valid").GetBoolean().Should().BeTrue();
    }
}
