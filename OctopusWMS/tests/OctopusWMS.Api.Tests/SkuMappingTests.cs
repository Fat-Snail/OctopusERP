using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-03 平台 SKU 映射测试：解析、套装展开、唯一约束与 CRUD。</summary>
public class SkuMappingTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public SkuMappingTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task GetList_ReturnsSeededMappings()
    {
        var resp = await _client.GetAsync("/api/sku-mappings");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().HaveCountGreaterThanOrEqualTo(3);
        rows.Should().Contain(x => x.GetProperty("platformSku").GetString() == "ASIN-B0CQ-TEST1"
                                && x.GetProperty("asin").GetString() == "B0CQTEST1");
    }

    [Fact]
    public async Task Resolve_PlatformSku_ReturnsLocalSku()
    {
        var resp = await _client.GetAsync("/api/sku-mappings/resolve?platform=amazon&platformSku=ASIN-B0CQ-TEST1");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        doc.RootElement.GetProperty("data").GetProperty("sku").GetString().Should().Be("SKU-IPHONE15PRO-001");
    }

    [Fact]
    public async Task Resolve_UnknownSku_Returns404()
    {
        var resp = await _client.GetAsync("/api/sku-mappings/resolve?platform=AMAZON&platformSku=NOT-EXIST");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(404);
    }

    [Fact]
    public async Task Resolve_ShopSpecificMapping_WinsOverGlobal()
    {
        var payload = new
        {
            platform = "AMAZON", shopId = "SHOP-X", platformSku = "ASIN-B0CQ-TEST1",
            sku = "SKU-SHOP-X", bundleQty = 1, barcodeType = "FNSKU",
        };
        (await _client.PutAsJsonAsync("/api/sku-mappings", payload)).EnsureSuccessStatusCode();

        var resp = await _client.GetAsync("/api/sku-mappings/resolve?platform=AMAZON&platformSku=ASIN-B0CQ-TEST1&shopId=SHOP-X");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("data").GetProperty("sku").GetString().Should().Be("SKU-SHOP-X");

        // 未指定店铺仍走全店通用映射
        var global = await _client.GetAsync("/api/sku-mappings/resolve?platform=AMAZON&platformSku=ASIN-B0CQ-TEST1");
        var globalDoc = await global.Content.ReadFromJsonAsync<JsonDocument>(_json);
        globalDoc!.RootElement.GetProperty("data").GetProperty("sku").GetString().Should().Be("SKU-IPHONE15PRO-001");
    }

    [Fact]
    public async Task Expand_BundleMultipliesQty_AndReportsUnresolved()
    {
        var payload = new
        {
            platform = "AMAZON",
            lines = new[]
            {
                new { platformSku = "ASIN-BUNDLE-2", quantity = 3m, shopId = (string?)null },
                new { platformSku = "ASIN-B0CQ-TEST1", quantity = 2m, shopId = (string?)null },
                new { platformSku = "UNKNOWN-SKU", quantity = 1m, shopId = (string?)null },
            },
        };
        var resp = await _client.PostAsJsonAsync("/api/sku-mappings/expand", payload);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        var lines = data.GetProperty("lines").EnumerateArray().ToList();
        lines.Should().HaveCount(2);
        lines.First(x => x.GetProperty("platformSku").GetString() == "ASIN-BUNDLE-2")
            .GetProperty("quantity").GetDecimal().Should().Be(6m);
        lines.First(x => x.GetProperty("platformSku").GetString() == "ASIN-B0CQ-TEST1")
            .GetProperty("quantity").GetDecimal().Should().Be(2m);
        data.GetProperty("unresolved").EnumerateArray().Select(x => x.GetString())
            .Should().ContainSingle().Which.Should().Be("UNKNOWN-SKU");
    }

    [Fact]
    public async Task Upsert_CreatesThenUpdatesInPlace()
    {
        var first = new
        {
            platform = "shopify", shopId = "", platformSku = "TSKU-CB03-1",
            sku = "SKU-A", bundleQty = 1, barcodeType = "EAN13", barcode = "6900000000001",
        };
        var resp1 = await _client.PutAsJsonAsync("/api/sku-mappings", first);
        var doc1 = await resp1.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var id = doc1!.RootElement.GetProperty("data").GetProperty("mappingId").GetInt64();
        id.Should().BeGreaterThan(0);

        var second = new
        {
            platform = "SHOPIFY", shopId = "", platformSku = "TSKU-CB03-1",
            sku = "SKU-B", bundleQty = 3, barcodeType = "EAN13", barcode = "6900000000001",
        };
        var resp2 = await _client.PutAsJsonAsync("/api/sku-mappings", second);
        var doc2 = await resp2.Content.ReadFromJsonAsync<JsonDocument>(_json);
        var data = doc2!.RootElement.GetProperty("data");
        data.GetProperty("mappingId").GetInt64().Should().Be(id);
        data.GetProperty("sku").GetString().Should().Be("SKU-B");
        data.GetProperty("bundleQty").GetInt32().Should().Be(3);
    }

    [Fact]
    public async Task DuplicateKey_IsRejectedByUniqueIndex()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.SkuMappings.Add(new WmsSkuMapping { MappingId = 9001, Platform = "DUP-PLATFORM", ShopId = "", PlatformSku = "DUP-SKU", Sku = "SKU-X", UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        db.SkuMappings.Add(new WmsSkuMapping { MappingId = 9002, Platform = "DUP-PLATFORM", ShopId = "", PlatformSku = "DUP-SKU", Sku = "SKU-Y", UpdatedAt = DateTime.UtcNow });
        var act = async () => await db.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }
}
