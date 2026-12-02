using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// CB-20 出库执行扩展：缺申报档案不得出库 → 打包称重写快照 → 多包裹拆包分摊。
/// </summary>
public class CrossBorderOutboundTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CrossBorderOutboundTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static async Task<(int Code, JsonElement Data, string Msg)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(),
            doc.RootElement.GetProperty("data"),
            doc.RootElement.GetProperty("msg").GetString() ?? "");
    }

    private long CreateOutbound(long plmProductId, string productName, string? destinationCountry, decimal qty = 10m)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var warehouse = db.Warehouses.First(x => x.WarehouseCode == "WH-CN-NINGBO");
        var order = new WmsOutboundOrder
        {
            OutboundType = "sales", WarehouseId = warehouse.WarehouseId,
            StockType = "bonded", Status = "pending", DestinationCountry = destinationCountry,
            Recipient = "CB20 Buyer", CreatedBy = 1, CreatedAt = DateTime.UtcNow,
            Items = new List<WmsOutboundItem>
            {
                new() { PlmProductId = plmProductId, ProductName = productName, RequestedQty = qty },
            },
        };
        db.OutboundOrders.Add(order);
        db.SaveChanges();
        return order.OutboundId;
    }

    [Fact]
    public async Task Ship_CrossBorderWithoutDeclaration_IsRejected()
    {
        // PLM 3 刻意未建跨境档案（规则中的 /validate 拦截样例）
        var id = CreateOutbound(3, "未建档商品", "DE");
        var (code, _, msg) = await Read(await _client.PutAsync($"/api/outbound/{id}/ship", null));
        code.Should().Be(400);
        msg.Should().Contain("申报信息不完整").And.Contain("HS Code");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.OutboundOrders.Find(id)!.Status.Should().Be("pending", "被拒后不得扣库存或改状态");
    }

    [Fact]
    public async Task Pack_WithDeclaration_WritesSnapshot_AndSplitsParcels()
    {
        // PLM 5 已建档（法式碎花连衣裙，见 DemoPlmCatalog）
        var id = CreateOutbound(DemoPlmCatalog.Dress.ProductId, DemoPlmCatalog.Dress.ProductName, "DE", 12m);
        var (code, snapshot, _) = await Read(await _client.GetAsync($"/api/outbound/{id}/declaration"));
        code.Should().Be(200);
        snapshot.GetProperty("lines").EnumerateArray().Should().NotBeEmpty();

        var packResp = await _client.PutAsJsonAsync($"/api/outbound/{id}/pack",
            new { weightKg = 9m, volumeM3 = 0.6m, parcelCount = 3 });
        var (packCode, packed, _) = await Read(packResp);
        packCode.Should().Be(200);
        packed.GetProperty("parcelCount").GetInt32().Should().Be(3);
        packed.GetProperty("declareInfoJson").GetString().Should().Contain("HsCode");

        var (_, parcels, _) = await Read(await _client.GetAsync($"/api/outbound/{id}/parcels"));
        var rows = parcels.GetProperty("parcels").EnumerateArray().ToList();
        rows.Should().HaveCount(3);
        rows.Sum(x => x.GetProperty("weightKg").GetDecimal()).Should().Be(9m);
        rows.Sum(x => x.GetProperty("volumeM3").GetDecimal()).Should().Be(0.6m);
    }
}
