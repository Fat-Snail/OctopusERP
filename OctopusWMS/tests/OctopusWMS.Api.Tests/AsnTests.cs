using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-10 ASN 测试：预约→到港→生成入库→差异确认后过账。</summary>
public class AsnTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public AsnTests(WmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task GetList_ReturnsSeededAsns_AndFilters()
    {
        var data = await ReadData("/api/asn");
        data.GetProperty("rows").GetArrayLength().Should().BeGreaterThanOrEqualTo(2);
        var arrived = await ReadData("/api/asn?status=arrived");
        arrived.GetProperty("rows").EnumerateArray().Should().OnlyContain(x => x.GetProperty("status").GetString() == "arrived");
    }

    [Fact]
    public async Task Arrive_ThenGenerateInbound_LinksOrder()
    {
        var (asnId, _) = await CreateAsn(1, Unique("Order"), 10);
        var arrive = await _client.PutAsJsonAsync($"/api/asn/{asnId}/arrive", new { });
        (await Code(arrive)).Should().Be(200);

        var gen = await _client.PutAsJsonAsync($"/api/asn/{asnId}/generate-inbound", new { });
        var data = await ReadDataFrom(gen);
        data.GetProperty("inboundOrderId").GetInt64().Should().BeGreaterThan(0);
        data.GetProperty("status").GetString().Should().Be("receiving");
    }

    [Fact]
    public async Task ReceiveExact_PostsInventoryImmediately()
    {
        var name = Unique("Exact");
        var (asnId, itemId) = await CreateAsn(1, name, 10);
        await _client.PutAsJsonAsync($"/api/asn/{asnId}/arrive", new { });
        await _client.PutAsJsonAsync($"/api/asn/{asnId}/generate-inbound", new { });

        var recv = await _client.PutAsJsonAsync($"/api/asn/{asnId}/receive",
            new { lines = new[] { new { itemId, receivedQty = 10m, damageQty = 0m } } });
        var data = await ReadDataFrom(recv);
        data.GetProperty("status").GetString().Should().Be("completed");
        (await InventoryQty(name)).Should().Be(10m);

        var diffs = await ReadData($"/api/asn/diffs?asnId={asnId}");
        diffs.GetProperty("rows").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task ReceiveShort_HoldsInventory_UntilDiffConfirmed()
    {
        var name = Unique("Short");
        var (asnId, itemId) = await CreateAsn(1, name, 10);
        await _client.PutAsJsonAsync($"/api/asn/{asnId}/arrive", new { });
        await _client.PutAsJsonAsync($"/api/asn/{asnId}/generate-inbound", new { });

        await _client.PutAsJsonAsync($"/api/asn/{asnId}/receive",
            new { lines = new[] { new { itemId, receivedQty = 8m, damageQty = 0m } } });
        (await InventoryQty(name)).Should().Be(0m); // 差异未确认，库存不得变动

        var diffs = await ReadData($"/api/asn/diffs?asnId={asnId}");
        var rows = diffs.GetProperty("rows").EnumerateArray().ToList();
        rows.Should().ContainSingle();
        rows[0].GetProperty("diffType").GetString().Should().Be("short");
        rows[0].GetProperty("diffQty").GetDecimal().Should().Be(2m);
        var diffId = rows[0].GetProperty("diffId").GetInt64();

        var confirm = await _client.PutAsJsonAsync($"/api/asn/diffs/{diffId}/confirm", new { approved = true });
        (await Code(confirm)).Should().Be(200);
        (await InventoryQty(name)).Should().Be(8m); // 接受实收
        (await ReadData($"/api/asn/{asnId}")).GetProperty("status").GetString().Should().Be("completed");
    }

    [Fact]
    public async Task ReceiveOver_RejectedDiff_PostsExpectedOnly()
    {
        var name = Unique("Over");
        var (asnId, itemId) = await CreateAsn(1, name, 10);
        await _client.PutAsJsonAsync($"/api/asn/{asnId}/arrive", new { });
        await _client.PutAsJsonAsync($"/api/asn/{asnId}/generate-inbound", new { });

        await _client.PutAsJsonAsync($"/api/asn/{asnId}/receive",
            new { lines = new[] { new { itemId, receivedQty = 12m, damageQty = 0m } } });
        var diffs = await ReadData($"/api/asn/diffs?asnId={asnId}");
        var diff = diffs.GetProperty("rows").EnumerateArray().Single();
        diff.GetProperty("diffType").GetString().Should().Be("over");
        var diffId = diff.GetProperty("diffId").GetInt64();

        (await Code(await _client.PutAsJsonAsync($"/api/asn/diffs/{diffId}/confirm", new { approved = false }))).Should().Be(200);
        (await InventoryQty(name)).Should().Be(10m); // 拒绝溢装：只按预期入账
    }

    private static string Unique(string prefix) => $"CB10-{prefix}-{Guid.NewGuid():N}"[..24];

    private async Task<(long AsnId, long ItemId)> CreateAsn(long warehouseId, string productName, decimal expectedQty)
    {
        var payload = new
        {
            warehouseId, stockType = "duty_paid", expectedArrivalAt = DateTime.UtcNow,
            remark = "CB-10 测试",
            items = new[] { new { plmProductId = (long?)1, productName, productCode = "CB10-TEST", expectedQty } },
        };
        var data = await ReadDataFrom(await _client.PostAsJsonAsync("/api/asn", payload));
        return (data.GetProperty("asnId").GetInt64(), data.GetProperty("items")[0].GetProperty("itemId").GetInt64());
    }

    private async Task<decimal> InventoryQty(string keyword)
    {
        var data = await ReadData($"/api/inventory?warehouseId=1&keyword={Uri.EscapeDataString(keyword)}");
        var rows = data.GetProperty("rows").EnumerateArray().ToList();
        return rows.Count == 0 ? 0m : rows.Sum(x => x.GetProperty("quantity").GetDecimal());
    }

    private static async Task<int> Code(HttpResponseMessage resp)
    {
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        return doc!.RootElement.GetProperty("code").GetInt32();
    }

    private async Task<JsonElement> ReadData(string url) => await ReadDataFrom(await _client.GetAsync(url));

    private static async Task<JsonElement> ReadDataFrom(HttpResponseMessage resp)
    {
        var text = await resp.Content.ReadAsStringAsync();
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        if (doc is null || !doc.RootElement.TryGetProperty("code", out _))
            throw new InvalidOperationException($"响应异常 {(int)resp.StatusCode}: {text}");
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        return doc.RootElement.GetProperty("data");
    }
}
