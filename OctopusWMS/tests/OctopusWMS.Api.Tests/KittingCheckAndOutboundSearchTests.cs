using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// YE-28 链路可查性补齐：
/// - 库存页「齐套检查」登录态接口（返回齐套率 + 缺料清单）
/// - 出库列表按关键字（出库单号/收货方/备注）搜索
/// </summary>
public class KittingCheckAndOutboundSearchTests
{
    private static HttpClient Client(out WmsTestFactory factory)
    {
        factory = new WmsTestFactory();
        return factory.CreateClient();
    }

    [Fact]
    public async Task KittingCheck_Anonymous_IsUnauthorized()
    {
        var client = Client(out var factory);
        using var _ = factory;
        using var req = new HttpRequestMessage(HttpMethod.Get,
            "/api/kitting/check?skuCode=MC-FRXX-LM-054-A&quantity=500");
        req.Headers.TryAddWithoutValidation("X-Test-Anonymous", "1");
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task KittingCheck_ReturnsKittingSummaryAndLines()
    {
        var client = Client(out var factory);
        using var _ = factory;
        var resp = await client.GetAsync("/api/kitting/check?skuCode=MC-FRXX-LM-054-A&quantity=500");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("complete").GetBoolean().Should().BeTrue();
        data.GetProperty("totalLines").GetInt32().Should().Be(3);
        data.GetProperty("satisfiedLines").GetInt32().Should().Be(3);
        data.GetProperty("rate").GetDecimal().Should().Be(1m);
        data.GetProperty("lines").GetArrayLength().Should().Be(3);
        data.GetProperty("shortages").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task OutboundList_Keyword_FiltersByOutboundCode()
    {
        var client = Client(out var factory);
        using var _ = factory;
        var doc = await client.GetFromJsonAsync<JsonDocument>(
            "/api/outbound?keyword=OUT-LS-001", new JsonSerializerOptions(JsonSerializerDefaults.Web));
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("total").GetInt32().Should().Be(1);
        var rows = data.GetProperty("rows");
        rows.GetArrayLength().Should().Be(1);
        rows[0].GetProperty("outboundCode").GetString().Should().Be("OUT-LS-001");
    }
}
