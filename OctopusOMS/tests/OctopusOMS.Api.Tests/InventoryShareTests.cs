using FluentAssertions;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Tests;

/// <summary>CB-17 多渠道库存共享：按 PLM 展开覆盖、非可售态隔离、在途不可售。</summary>
public class InventoryShareTests : IClassFixture<OmsTestFactory>
{
    private readonly OmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public InventoryShareTests(OmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private async Task<(int Code, JsonElement Data)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"));
    }

    [Fact]
    public async Task ApplyByPlm_OverwritesAllChannelSkus()
    {
        // PLM 4 在种子里有多个跨境渠道映射，全部应被覆盖为同一可售值（防超卖）
        var (code, data) = await Read(await _client.PostAsJsonAsync("/api/inventory/wms/apply-plm", new
        {
            plmProductId = 4L, warehouseCode = "WH-SHARE-DE", availableQty = 37,
            stockType = "duty_paid", inTransitQty = 11, countryCode = "DE",
        }));
        code.Should().Be(200);
        data.GetProperty("affected").GetInt32().Should().BeGreaterThanOrEqualTo(2);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var skus = db.SkuMappings.Where(x => x.PlmProductId == 4).Select(x => x.ChannelSkuCode).ToList();
        foreach (var sku in skus)
        {
            var rows = db.InventoryStocks.Where(x => x.ChannelSkuCode == sku && x.WarehouseCode == "WH-SHARE-DE").ToList();
            rows.Should().HaveCount(1);
            rows[0].AvailableQty.Should().Be(37);
            rows[0].InTransitQty.Should().Be(11);
            rows[0].CountryCode.Should().Be("DE");
        }
    }

    [Fact]
    public async Task ApplyByPlm_NonSellableStock_GetsZeroAvailable()
    {
        var (code, _) = await Read(await _client.PostAsJsonAsync("/api/inventory/wms/apply-plm", new
        {
            plmProductId = 5L, warehouseCode = "WH-SHARE-BOND", availableQty = 99,
            stockType = "bonded", inTransitQty = 0, countryCode = "FR",
        }));
        code.Should().Be(200);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var rows = db.InventoryStocks.Where(x => x.WarehouseCode == "WH-SHARE-BOND").ToList();
        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(x => x.AvailableQty == 0 && x.StockType == "bonded");
    }

    [Fact]
    public async Task ChannelAggregate_DeductsInTransit_AndSkipsNonSellable()
    {
        const string sku = "SHARE-CHK-SKU";
        await _client.PostAsJsonAsync("/api/inventory/wms/apply", new
        {
            channelSkuCode = sku, warehouseCode = "WH-CHK-A", availableQty = 20, plmProductId = (long?)null,
        });
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
            var row = db.InventoryStocks.First(x => x.ChannelSkuCode == sku && x.WarehouseCode == "WH-CHK-A");
            row.InTransitQty = 8;
            row.UpdatedAt = DateTime.UtcNow;
            db.InventoryStocks.Add(new OmsInventoryStock
            {
                ChannelSkuCode = sku, WarehouseCode = "WH-CHK-B", PlmProductId = null,
                AvailableQty = 100, LockedQty = 0, StockType = "defect", UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        // shop 6 为跨境仿真店铺；汇总按 SKU 覆盖所有仓，20-8=12，defect 仓 100 不计入。
        var (code, data) = await Read(await _client.PostAsJsonAsync("/api/inventory/push/6", new { skuCodes = new[] { sku } }));
        code.Should().Be(200);
        var result = data.EnumerateArray().Single(x => x.GetProperty("channelSkuCode").GetString() == sku);
        result.GetProperty("quantity").GetInt32().Should().Be(12);
    }

}
