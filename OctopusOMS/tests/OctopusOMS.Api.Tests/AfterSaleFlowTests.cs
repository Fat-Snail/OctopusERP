using FluentAssertions;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>FR-07 售后流程：退款/退货/换货/补发四类型状态机、库存与订单联动、审计。</summary>
public class AfterSaleFlowTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public AfterSaleFlowTests(OmsTestFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task InvalidTypeAndSupplementAmount_AreRejected()
    {
        var orderId = await CreatePaidOrder(100m, "TB-IPH15PRO-256");
        var invalidType = await Post("/api/after-sale", new
        {
            orderId, type = "bogus", amount = 10m, reason = "x", note = ""
        });
        Code(invalidType).Should().Be(400);

        var badAmount = await Post("/api/after-sale", new
        {
            orderId, type = "supplement", amount = 50m, reason = "x", note = ""
        });
        Code(badAmount).Should().Be(400);
    }

    [Fact]
    public async Task ReturnFlow_RestocksItem_AndMarksOrderRefunded()
    {
        var sku = $"RET-{Guid.NewGuid():N}";
        var wh = $"WH-RET-{Guid.NewGuid().ToString("N")[..5]}";
        var orderId = await CreatePaidOrder(100m, sku);
        await Post("/api/inventory/wms/apply", new
        {
            channelSkuCode = sku, warehouseCode = wh, availableQty = 5, plmProductId = (long?)null
        });

        var created = await Post("/api/after-sale", new
        {
            orderId, type = "return", amount = 100m, reason = "质量问题", note = "退货退款",
            items = new[] { new { channelSkuCode = sku, quantity = 2m, amount = 200m } }
        });
        Code(created).Should().Be(200);
        var id = Data(created).GetProperty("afterSaleId").GetInt64();

        await Advance(id, "approve");
        await Advance(id, "process");
        var done = await Put($"/api/after-sale/{id}/complete", new { financeVoucherNo = "FIN-RET-001" });
        Code(done).Should().Be(200);

        // 库存回补：5 → 7
        var stocks = await Get($"/api/inventory/stocks?skuCode={sku}");
        Data(stocks).EnumerateArray().Single().GetProperty("availableQty").GetInt32().Should().Be(7);

        // 全额退货 → 订单 refunded
        var order = await Get($"/api/order/{orderId}");
        Data(order).GetProperty("status").GetString().Should().Be("refunded");
    }

    [Fact]
    public async Task ExchangeAndSupplement_DeductStock_AndRecordWmsOutbound()
    {
        var sku = $"EXC-{Guid.NewGuid():N}";
        var wh = $"WH-EXC-{Guid.NewGuid().ToString("N")[..5]}";
        var orderId = await CreatePaidOrder(100m, sku);
        await Post("/api/inventory/wms/apply", new
        {
            channelSkuCode = sku, warehouseCode = wh, availableQty = 10, plmProductId = (long?)null
        });

        foreach (var type in new[] { "exchange", "supplement" })
        {
            var created = await Post("/api/after-sale", new
            {
                orderId, type, amount = 0m, reason = "换货/补发", note = "",
                items = new[] { new { channelSkuCode = sku, quantity = 1m, amount = 0m } }
            });
            Code(created).Should().Be(200);
            var id = Data(created).GetProperty("afterSaleId").GetInt64();
            await Advance(id, "approve");
            await Advance(id, "process");
            var done = await Put($"/api/after-sale/{id}/complete", new { wmsOutboundOrderId = 9001L });
            Code(done).Should().Be(200);
            Data(done).GetProperty("wmsOutboundOrderId").GetInt64().Should().Be(9001);
        }

        // 两次各扣 1：10 → 8
        var stocks = await Get($"/api/inventory/stocks?skuCode={sku}");
        Data(stocks).EnumerateArray().Single().GetProperty("availableQty").GetInt32().Should().Be(8);
    }

    [Fact]
    public async Task IllegalTransition_IsRejected_AndAuditRecordsFlow()
    {
        var orderId = await CreatePaidOrder(100m, "TB-MI14-256");
        var created = await Post("/api/after-sale", new
        {
            orderId, type = "refund", amount = 50m, reason = "部分退款", note = ""
        });
        var id = Data(created).GetProperty("afterSaleId").GetInt64();

        // pending → completed 非法（跳过 approve/process）
        var illegal = await Put($"/api/after-sale/{id}/complete", new { financeVoucherNo = "X" });
        Code(illegal).Should().Be(400);

        // 正常流转：pending → approved → processing → completed
        await Advance(id, "approve");
        await Advance(id, "process");
        var done = await Put($"/api/after-sale/{id}/complete", new { financeVoucherNo = "FIN-PARTIAL" });
        Code(done).Should().Be(200);
        Data(done).GetProperty("financeVoucherNo").GetString().Should().Be("FIN-PARTIAL");

        // 部分退款不改订单状态
        var order = await Get($"/api/order/{orderId}");
        Data(order).GetProperty("status").GetString().Should().NotBe("refunded");

        var audit = await Get($"/api/after-sale/{id}/audit");
        var actions = Data(audit).EnumerateArray()
            .Select(x => x.GetProperty("action").GetString()).ToList();
        actions.Should().Contain("create").And.Contain("approve")
            .And.Contain("start_processing").And.Contain("complete");
    }

    // ── helpers ───────────────────────────────────────────────────────

    private async Task<long> CreatePaidOrder(decimal price, string sku)
    {
        var resp = await Post("/api/order", new
        {
            shopId = 1L, externalOrderNo = $"AF-{Guid.NewGuid():N}", customerName = "售后测试",
            items = new[] { new { channelSkuCode = sku, productName = "test", spec = "", quantity = 1m, unitPrice = price } }
        });
        var id = Data(resp).GetProperty("orderId").GetInt64();
        await Put($"/api/order/{id}/pay", new { amount = price });
        return id;
    }

    private async Task Advance(long id, string action)
    {
        var resp = await Put($"/api/after-sale/{id}/{action}", new { note = $"test {action}" });
        Code(resp).Should().Be(200);
    }

    private async Task<JsonDocument> Post(string url, object body)
    {
        var resp = await _client.PostAsJsonAsync(url, body, Json);
        return (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
    }

    private async Task<JsonDocument> Put(string url, object body)
    {
        var resp = await _client.PutAsJsonAsync(url, body, Json);
        var text = await resp.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException($"PUT {url} 返回空内容，状态码 {(int)resp.StatusCode}");
        return JsonDocument.Parse(text);
    }

    private async Task<JsonDocument> Get(string url)
    {
        var resp = await _client.GetAsync(url);
        return (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
    }

    private static JsonElement Data(JsonDocument doc) => doc.RootElement.GetProperty("data");
    private static int Code(JsonDocument doc) => doc.RootElement.GetProperty("code").GetInt32();
}
