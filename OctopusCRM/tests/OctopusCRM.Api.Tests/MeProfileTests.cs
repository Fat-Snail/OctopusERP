using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace OctopusCRM.Api.Tests;

/// <summary>GET /api/me 身份与租户上下文：UMC 不可达时留空，绝不伪造租户。</summary>
public class MeProfileTests : IClassFixture<CrmTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public MeProfileTests(CrmTestFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task GetMe_ReturnsScopeLabel_AndDoesNotFabricateTenantWhenUmcUnavailable()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        req.Headers.Add("X-Test-UserId", "1");
        req.Headers.Add("X-Test-Role", "editor");
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("userId").GetInt64().Should().Be(1);
        data.GetProperty("scopeLabel").GetString().Should().NotBeNullOrEmpty();
        data.TryGetProperty("tenant", out var tenant).Should().BeTrue();
        tenant.ValueKind.Should().BeOneOf(JsonValueKind.Null, JsonValueKind.String);
        if (tenant.ValueKind == JsonValueKind.String) tenant.GetString().Should().BeEmpty();
        data.TryGetProperty("dept", out _).Should().BeTrue();
        data.TryGetProperty("tenantId", out _).Should().BeTrue();
    }
}
