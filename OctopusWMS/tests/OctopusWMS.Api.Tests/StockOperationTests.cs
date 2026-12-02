using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-14 库内作业复用测试：盘点/冻结按库存属性隔离，差异过账留痕。</summary>
public class StockOperationTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public StockOperationTests(WmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task Stocktake_OnlyCoversRequestedStockType()
    {
        var name = Unique("Scope");
        await ReceiveAsn(5, "bonded", name, 10);
        await ReceiveAsn(5, "duty_paid", name, 5);

        var task = await ReadDataFrom(await _client.PostAsJsonAsync("/api/stocktake",
            new { warehouseId = 5L, remark = "保税盘点", stockType = "bonded" }));
        task.GetProperty("stockType").GetString().Should().Be("bonded");
        task.GetProperty("items").EnumerateArray().Should().OnlyContain(x =>
            x.GetProperty("stockType").GetString() == "bonded");
    }

    [Fact]
    public async Task StocktakeApplyDiff_AdjustsBondedOnly_AndWritesLedger()
    {
        var name = Unique("Diff");
        await ReceiveAsn(5, "bonded", name, 10);
        await ReceiveAsn(5, "duty_paid", name, 5);

        var task = await ReadDataFrom(await _client.PostAsJsonAsync("/api/stocktake",
            new { warehouseId = 5L, remark = "保税盘点", stockType = "bonded" }));
        var taskId = task.GetProperty("stocktakeId").GetInt64();
        var item = task.GetProperty("items").EnumerateArray().Single();
        var itemId = item.GetProperty("itemId").GetInt64();

        var submitted = await _client.PutAsJsonAsync($"/api/stocktake/{taskId}/submit",
            new[] { new { itemId, actualQty = 8m } });
        (await Code(submitted)).Should().Be(200);
        (await Code(await _client.PutAsJsonAsync($"/api/stocktake/{taskId}/apply-diff", new { }))).Should().Be(200);

        var rows = (await ReadData($"/api/inventory?warehouseId=5&keyword={Uri.EscapeDataString(name)}"))
            .GetProperty("rows").EnumerateArray().ToList();
        rows.Single(x => x.GetProperty("stockType").GetString() == "bonded")
            .GetProperty("quantity").GetDecimal().Should().Be(8);
        rows.Single(x => x.GetProperty("stockType").GetString() == "duty_paid")
            .GetProperty("quantity").GetDecimal().Should().Be(5);

        var ledger = await ReadData($"/api/stock-ledger?warehouseId=5&stockType=bonded&refNo={task.GetProperty("stocktakeCode").GetString()}");
        ledger.GetProperty("rows").EnumerateArray().Should().ContainSingle(x =>
            x.GetProperty("quantity").GetDecimal() == -2m && x.GetProperty("refType").GetString() == "STOCKTAKE");
    }

    [Fact]
    public async Task Freeze_UpdatesAvailable_AndRejectsOverFreeze()
    {
        var name = Unique("Freeze");
        await ReceiveAsn(1, "duty_paid", name, 10);
        var row = (await ReadData($"/api/inventory?warehouseId=1&keyword={Uri.EscapeDataString(name)}"))
            .GetProperty("rows").EnumerateArray().Single();
        var id = row.GetProperty("inventoryId").GetInt64();

        (await Code(await _client.PutAsJsonAsync($"/api/inventory/{id}/freeze", new { lockedQty = 4m }))).Should().Be(200);
        var after = (await ReadData($"/api/inventory?warehouseId=1&keyword={Uri.EscapeDataString(name)}"))
            .GetProperty("rows").EnumerateArray().Single();
        after.GetProperty("reservedQuantity").GetDecimal().Should().Be(4);
        after.GetProperty("availableQuantity").GetDecimal().Should().Be(6);

        (await Code(await _client.PutAsJsonAsync($"/api/inventory/{id}/freeze", new { lockedQty = 999m }))).Should().Be(400);
        var unchanged = (await ReadData($"/api/inventory?warehouseId=1&keyword={Uri.EscapeDataString(name)}"))
            .GetProperty("rows").EnumerateArray().Single();
        unchanged.GetProperty("reservedQuantity").GetDecimal().Should().Be(4);
    }

    private static string Unique(string prefix) => $"CB14-{prefix}-{Guid.NewGuid():N}"[..26];

    private async Task ReceiveAsn(long warehouseId, string stockType, string productName, decimal qty)
    {
        var asnData = await ReadDataFrom(await _client.PostAsJsonAsync("/api/asn", new
        {
            warehouseId, stockType, expectedArrivalAt = DateTime.UtcNow,
            items = new[] { new { plmProductId = (long?)1, productName, productCode = "CB14-TEST", expectedQty = qty } },
        }));
        var asnId = asnData.GetProperty("asnId").GetInt64();
        var itemId = asnData.GetProperty("items")[0].GetProperty("itemId").GetInt64();
        await _client.PutAsJsonAsync($"/api/asn/{asnId}/arrive", new { });
        await _client.PutAsJsonAsync($"/api/asn/{asnId}/generate-inbound", new { });
        (await Code(await _client.PutAsJsonAsync($"/api/asn/{asnId}/receive",
            new { lines = new[] { new { itemId, receivedQty = qty, damageQty = 0m } } }))).Should().Be(200);
    }

    private static async Task<int> Code(HttpResponseMessage resp)
    {
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        return doc!.RootElement.GetProperty("code").GetInt32();
    }

    private async Task<JsonElement> ReadData(string url) => await ReadDataFrom(await _client.GetAsync(url));

    private static async Task<JsonElement> ReadDataFrom(HttpResponseMessage resp)
    {
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        return doc.RootElement.GetProperty("data");
    }
}
