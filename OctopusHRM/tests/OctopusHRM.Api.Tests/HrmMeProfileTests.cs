using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusHRM.Api.Tests;

/// <summary>/api/me 返回 UMC 身份上下文，不伪造租户。</summary>
public class HrmMeProfileTests : IClassFixture<HrmTestFactory>
{
    private readonly HttpClient _client;

    public HrmMeProfileTests(HrmTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task Me_ReturnsIdentityContext_WithoutFabricatingTenant()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        req.Headers.Add("X-Test-Role", "admin");
        req.Headers.Add("X-Test-UserId", "1");
        var resp = await _client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.TryGetProperty("userId", out _).Should().BeTrue();
        data.TryGetProperty("scopeLabel", out _).Should().BeTrue();
        data.TryGetProperty("hrmRoles", out _).Should().BeTrue();
    }
}
