using FluentAssertions;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>P2：订单履约聚合必须返回统一 links 契约。</summary>
public class RelatedLinksTests(OmsTestFactory factory) : IClassFixture<OmsTestFactory>
{
    [Fact]
    public async Task Fulfillment_ReturnsUniformLinks()
    {
        var client = factory.CreateClient();
        var ordersResp = await client.GetAsync("/api/order?pageNum=1&pageSize=5");
        ordersResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var ordersJson = await ordersResp.Content.ReadFromJsonAsync<JsonDocument>();
        var rows = ordersJson!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();

        var firstId = rows[0].GetProperty("orderId").GetInt64();
        var resp = await client.GetAsync($"/api/order/{firstId}/fulfillment");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await resp.Content.ReadFromJsonAsync<JsonDocument>();
        var data = json!.RootElement.GetProperty("data");
        data.GetProperty("orderId").GetInt64().Should().Be(firstId);
        data.GetProperty("links").EnumerateArray().Should().NotBeNull();
    }

    [Fact]
    public async Task Fulfillment_ForMissingOrder_Returns404()
    {
        var client = factory.CreateClient();
        var resp = await client.GetAsync("/api/order/99999999/fulfillment");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await resp.Content.ReadFromJsonAsync<JsonDocument>();
        json!.RootElement.GetProperty("code").GetInt32().Should().Be(404);
    }
}
