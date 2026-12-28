using FluentAssertions;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>CB-32：售后完成后落 webhook 事件并暴露查询端点；测试用 WMS 契约桩。</summary>
public class AfterSaleWebhookTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public AfterSaleWebhookTests(OmsTestFactory factory) => _client = factory.CreateClient();

    private async Task<(int Code, JsonElement Data)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"));
    }

    [Fact]
    public async Task CompletingAfterSale_RecordsWebhookEvent()
    {
        // 从种子订单创建一条退款售后，走完状态机到 completed
        var orders = await _client.GetFromJsonAsync<JsonDocument>("/api/order?status=paid&pageSize=1");
        var orderId = orders!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray()
            .First().GetProperty("orderId").GetInt64();
        var (cc, created) = await Read(await _client.PostAsJsonAsync("/api/after-sale", new
        {
            orderId, type = "refund", amount = 1m, reason = "CB-32 联动测试", note = "",
        }));
        cc.Should().Be(200);
        var id = created.GetProperty("afterSaleId").GetInt64();
        await _client.PutAsJsonAsync($"/api/after-sale/{id}/approve", new { note = "" });
        await _client.PutAsJsonAsync($"/api/after-sale/{id}/process", new { note = "" });
        var (code, _) = await Read(await _client.PutAsJsonAsync($"/api/after-sale/{id}/complete",
            new { note = "CB-32 联动" }));
        code.Should().Be(200);

        var hooks = await _client.GetFromJsonAsync<JsonDocument>("/api/after-sale/webhooks");
        hooks!.RootElement.GetProperty("data").EnumerateArray()
            .Should().Contain(x => x.GetProperty("status").GetString() == "success"
                && x.GetProperty("afterSaleNo").GetString() == created.GetProperty("afterSaleNo").GetString());
    }
}
