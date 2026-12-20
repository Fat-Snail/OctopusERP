using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

public class InternalStockContractTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Secret = "retail-internal-secret-dev";

    public InternalStockContractTests(WmsTestFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Available_RequiresInternalSecret_AndAggregatesSellableQuantity()
    {
        var anonymous = await _client.GetAsync("/api/internal/stock/available");
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/internal/stock/available");
        req.Headers.Add("X-Internal-Secret", Secret);
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        var rows = doc!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(x => x.GetProperty("availableQty").GetDecimal() >= 0);
        rows.Any(x => x.GetProperty("productCode").GetString() == "MAT-EY-001").Should().BeTrue();
    }
}
