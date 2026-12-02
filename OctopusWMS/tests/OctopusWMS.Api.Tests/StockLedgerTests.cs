using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-11 保税/完税分账测试：库存不串账 + 流水可追溯。</summary>
public class StockLedgerTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public StockLedgerTests(WmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task Types_Endpoint_ReturnsAllowedStockTypes()
    {
        var data = await ReadData("/api/stock-ledger/types");
        data.EnumerateArray().Select(x => x.GetString())
            .Should().BeEquivalentTo(new[] { "bonded", "defect", "duty_paid", "inspect", "return" });
    }

    [Fact]
    public async Task SameProduct_DifferentStockTypes_AreSeparateInventories()
    {
        var name = Unique("Split");
        await ReceiveAsn(5, "bonded", name, 10);
        await ReceiveAsn(5, "duty_paid", name, 5);

        var rows = (await ReadData($"/api/inventory?warehouseId=5&keyword={Uri.EscapeDataString(name)}"))
            .GetProperty("rows").EnumerateArray().ToList();
        rows.Should().HaveCount(2);
        rows.Single(x => x.GetProperty("stockType").GetString() == "bonded")
            .GetProperty("quantity").GetDecimal().Should().Be(10);
        rows.Single(x => x.GetProperty("stockType").GetString() == "duty_paid")
            .GetProperty("quantity").GetDecimal().Should().Be(5);
    }

    [Fact]
    public async Task BondedReceipt_WritesLedgerWithBondedRegime()
    {
        var name = Unique("Ledger");
        var asnNo = await ReceiveAsn(5, "bonded", name, 7);

        var ledger = await ReadData($"/api/stock-ledger?warehouseId=5&stockType=bonded&refNo={Uri.EscapeDataString(asnNo)}");
        var rows = ledger.GetProperty("rows").EnumerateArray().ToList();
        rows.Should().ContainSingle();
        rows[0].GetProperty("quantity").GetDecimal().Should().Be(7);
        rows[0].GetProperty("balanceAfter").GetDecimal().Should().Be(7);
        rows[0].GetProperty("refType").GetString().Should().Be("ASN");
        rows[0].GetProperty("customsRegime").GetString().Should().Be("1210");
    }

    [Fact]
    public async Task BondedOutbound_NeverConsumesDutyPaidStock()
    {
        var name = Unique("Outbound");
        await ReceiveAsn(5, "bonded", name, 10);
        await ReceiveAsn(5, "duty_paid", name, 5);

        var create = new
        {
            outboundType = "sales", warehouseId = 5L, stockType = "bonded",
            recipient = "CB-11 测试", shipAddress = "测试地址",
            items = new[] { new { plmProductId = (long?)1, productName = name, requestedQty = 8m, shippedQty = 0m } },
        };
        var order = await ReadDataFrom(await _client.PostAsJsonAsync("/api/outbound", create));
        var orderId = order.GetProperty("outboundId").GetInt64();
        (await Code(await _client.PutAsJsonAsync($"/api/outbound/{orderId}/ship", new { }))).Should().Be(200);

        var rows = (await ReadData($"/api/inventory?warehouseId=5&keyword={Uri.EscapeDataString(name)}"))
            .GetProperty("rows").EnumerateArray().ToList();
        rows.Single(x => x.GetProperty("stockType").GetString() == "bonded")
            .GetProperty("quantity").GetDecimal().Should().Be(2);
        rows.Single(x => x.GetProperty("stockType").GetString() == "duty_paid")
            .GetProperty("quantity").GetDecimal().Should().Be(5);

        var outLedger = await ReadData($"/api/stock-ledger?warehouseId=5&stockType=bonded&refNo={Uri.EscapeDataString(order.GetProperty("outboundCode").GetString()!)}");
        outLedger.GetProperty("rows").EnumerateArray().Should().ContainSingle(x =>
            x.GetProperty("quantity").GetDecimal() == -8m);
    }

    [Fact]
    public async Task NegativeAdjust_BelowZero_IsRejected()
    {
        var name = Unique("Adjust");
        await ReceiveAsn(1, "duty_paid", name, 3);
        var row = (await ReadData($"/api/inventory?warehouseId=1&keyword={Uri.EscapeDataString(name)}"))
            .GetProperty("rows").EnumerateArray().Single();
        var id = row.GetProperty("inventoryId").GetInt64();

        var resp = await _client.PutAsJsonAsync($"/api/inventory/{id}/adjust", new { delta = -10m, reason = "超扣测试" });
        (await Code(resp)).Should().Be(404); // 守卫拒绝，按库存不存在处理

        var after = (await ReadData($"/api/inventory?warehouseId=1&keyword={Uri.EscapeDataString(name)}"))
            .GetProperty("rows").EnumerateArray().Single();
        after.GetProperty("quantity").GetDecimal().Should().Be(3);
    }

    private static string Unique(string prefix) => $"CB11-{prefix}-{Guid.NewGuid():N}"[..26];

    /// <summary>建 ASN → 到港 → 生成入库 → 实收过账，返回 ASN 单号。</summary>
    private async Task<string> ReceiveAsn(long warehouseId, string stockType, string productName, decimal qty)
    {
        var asnData = await ReadDataFrom(await _client.PostAsJsonAsync("/api/asn", new
        {
            warehouseId, stockType, expectedArrivalAt = DateTime.UtcNow,
            items = new[] { new { plmProductId = (long?)1, productName, productCode = "CB11-TEST", expectedQty = qty } },
        }));
        var asnId = asnData.GetProperty("asnId").GetInt64();
        var itemId = asnData.GetProperty("items")[0].GetProperty("itemId").GetInt64();
        await _client.PutAsJsonAsync($"/api/asn/{asnId}/arrive", new { });
        await _client.PutAsJsonAsync($"/api/asn/{asnId}/generate-inbound", new { });
        (await Code(await _client.PutAsJsonAsync($"/api/asn/{asnId}/receive",
            new { lines = new[] { new { itemId, receivedQty = qty, damageQty = 0m } } }))).Should().Be(200);
        return asnData.GetProperty("asnNo").GetString()!;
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
