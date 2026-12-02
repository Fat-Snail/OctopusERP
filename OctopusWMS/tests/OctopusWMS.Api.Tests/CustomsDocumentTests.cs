using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-09 报关单据：从出库/头程生成申报快照、监管方式校验、归档检索。</summary>
public class CustomsDocumentTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CustomsDocumentTests(WmsTestFactory factory)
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

    private long CreateOutbound()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var order = new WmsOutboundOrder
        {
            OutboundType = "sales", WarehouseId = db.Warehouses.First(x => x.WarehouseCode == "WH-CN-NINGBO").WarehouseId,
            StockType = "bonded", Status = "shipped", DestinationCountry = "DE",
            CreatedBy = 1, CreatedAt = DateTime.UtcNow, ShippedAt = DateTime.UtcNow,
            Items = new List<WmsOutboundItem>
            {
                new() { PlmProductId = DemoPlmCatalog.Dress.ProductId, ProductName = DemoPlmCatalog.Dress.ProductName,
                    RequestedQty = 2, ShippedQty = 2 },
            },
        };
        db.OutboundOrders.Add(order);
        db.SaveChanges();
        return order.OutboundId;
    }

    [Fact]
    public async Task Seed_HasCustomsDocuments()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.CustomsDocuments.Any(x => x.DocNo == "DEC-DEMO-0001").Should().BeTrue();
        db.CustomsDocuments.Any(x => x.DocNo == "INV-DEMO-0001").Should().BeTrue();
    }

    [Fact]
    public async Task Generate_Declaration_ContainsHsCodeFromProfile()
    {
        var outboundId = CreateOutbound();
        var (code, data, _) = await Read(await _client.PostAsJsonAsync("/api/customs-documents/generate",
            new { docType = "customs_declaration", outboundId, customsRegime = "9610", destinationCountry = "DE" }));
        code.Should().Be(200);
        data.GetProperty("declareJson").GetString().Should().Contain(DemoPlmCatalog.Dress.HsCode);
        long docId = data.GetProperty("docId").GetInt64();

        var (archiveCode, archived, _) = await Read(await _client.PostAsJsonAsync($"/api/customs-documents/{docId}/archive", new { }));
        archiveCode.Should().Be(200);
        archived.GetProperty("status").GetString().Should().Be("archived");
        archived.GetProperty("fileUrl").GetString().Should().Contain("sim://docs/");
    }

    [Fact]
    public async Task Generate_RejectsInvalidRegime()
    {
        var (code, _, msg) = await Read(await _client.PostAsJsonAsync("/api/customs-documents/generate",
            new { docType = "customs_declaration", outboundId = CreateOutbound(), customsRegime = "9999", destinationCountry = "DE" }));
        code.Should().Be(400);
        msg.Should().Contain("监管方式");
    }

    [Fact]
    public async Task Generate_RejectsUnknownDocType()
    {
        var (code, _, msg) = await Read(await _client.PostAsJsonAsync("/api/customs-documents/generate",
            new { docType = "unknown", outboundId = CreateOutbound(), customsRegime = "9610", destinationCountry = "DE" }));
        code.Should().Be(400);
        msg.Should().Contain("单据类型");
    }
}
