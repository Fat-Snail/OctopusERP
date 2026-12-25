using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace OctopusCRM.Api.Tests;

/// <summary>GET /api/quote?rules=... 动态条件查询集成回归。</summary>
public class QuoteFilterApiTests : IClassFixture<CrmTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public QuoteFilterApiTests(CrmTestFactory factory) => _client = factory.CreateClient();

    private async Task<JsonDocument> ListAsync(string url)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("X-Test-UserId", "1");
        req.Headers.Add("X-Test-Role", "editor");
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
    }

    [Fact]
    public async Task QuoteList_DynamicRules_FiltersByStatus()
    {
        var rules = """{"logic":"AND","rules":[{"field":"status","operator":"eq","value":"draft"}]}""";
        var doc = await ListAsync("/api/quote?rules=" + Uri.EscapeDataString(rules));
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows");
        rows.GetArrayLength().Should().BeGreaterThanOrEqualTo(1);
        foreach (var row in rows.EnumerateArray())
            row.GetProperty("status").GetString().Should().Be("draft");
    }

    [Fact]
    public async Task QuoteList_DynamicRules_InvalidJsonDoesNotFail()
    {
        var doc = await ListAsync("/api/quote?rules=" + Uri.EscapeDataString("{bad-json"));
        doc.RootElement.GetProperty("data").GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(0);
    }
}
