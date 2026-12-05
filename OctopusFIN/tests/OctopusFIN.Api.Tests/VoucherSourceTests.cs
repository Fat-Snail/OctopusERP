using FluentAssertions;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

/// <summary>P2：凭证反查源单据必须按 SourceRef 路由并返回统一 links。</summary>
public class VoucherSourceTests(FinTestFactory factory) : IClassFixture<FinTestFactory>
{
    [Fact]
    public async Task Source_ReturnsUniformLinks()
    {
        var client = factory.CreateClient();
        var listResp = await client.GetAsync("/api/voucher?pageNum=1&pageSize=50");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var listJson = await listResp.Content.ReadFromJsonAsync<JsonDocument>();
        var rows = listJson!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();

        var firstId = rows[0].GetProperty("voucherId").GetInt64();
        var resp = await client.GetAsync($"/api/voucher/{firstId}/source");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await resp.Content.ReadFromJsonAsync<JsonDocument>();
        var data = json!.RootElement.GetProperty("data");
        data.GetProperty("voucherId").GetInt64().Should().Be(firstId);
        data.GetProperty("links").EnumerateArray().Should().NotBeNull();
    }
}
