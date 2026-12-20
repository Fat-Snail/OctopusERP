using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

public class InternalOrderMrpContractTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public InternalOrderMrpContractTests(OmsTestFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Orders_ExposePlmProductIdForMrpDemandMapping()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/internal/orders");
        req.Headers.Add("X-Internal-Secret", "retail-internal-secret-dev");
        var resp = await _client.SendAsync(req);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var items = doc.RootElement.GetProperty("data").EnumerateArray()
            .SelectMany(o => o.GetProperty("items").EnumerateArray()).ToList();
        items.Should().NotBeEmpty();
        items.Any(x => x.TryGetProperty("plmProductId", out var p)
            && p.ValueKind == JsonValueKind.Number && p.GetInt64() > 0).Should().BeTrue();
    }
}
