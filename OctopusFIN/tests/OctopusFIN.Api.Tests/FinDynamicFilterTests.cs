using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

/// <summary>凭证自定义筛选白名单规则与 /api/me 身份上下文。</summary>
public class FinDynamicFilterTests : IClassFixture<FinTestFactory>
{
    private readonly HttpClient _client;

    public FinDynamicFilterTests(FinTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static HttpRequestMessage Req(string url) =>
        new(HttpMethod.Get, url)
        {
            Headers = { { "X-Test-Role", "admin" }, { "X-Test-UserId", "1" } }
        };

    private async Task<(List<JsonElement> Rows, int Total, HttpStatusCode Status)> GetVouchersAsync(string rules)
    {
        var resp = await _client.SendAsync(Req("/api/voucher?pageNum=1&pageSize=50&rules=" + Uri.EscapeDataString(rules)));
        if (!resp.IsSuccessStatusCode) return ([], 0, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data");
        return (data.GetProperty("rows").EnumerateArray().ToList(), data.GetProperty("total").GetInt32(), resp.StatusCode);
    }

    [Fact]
    public async Task Rules_AndLogic_NarrowsVouchers()
    {
        var (_, all, _) = await GetVouchersAsync("{}");
        all.Should().BeGreaterThan(0);
        var (rows, total, status) = await GetVouchersAsync(
            """{"logic":"AND","rules":[{"field":"status","operator":"eq","value":"draft"}]}""");
        status.Should().Be(HttpStatusCode.OK);
        total.Should().BeLessThanOrEqualTo(all);
        rows.Should().OnlyContain(r => r.GetProperty("status").GetString() == "draft");
    }

    [Fact]
    public async Task Rules_UnknownFieldOrOperator_IsIgnored()
    {
        var (_, all, _) = await GetVouchersAsync("{}");
        var (_, total, status) = await GetVouchersAsync(
            """{"logic":"AND","rules":[{"field":"secretField","operator":"eq","value":"x"},{"field":"status","operator":"drop","value":"x"}]}""");
        status.Should().Be(HttpStatusCode.OK);
        total.Should().Be(all);
    }

    [Fact]
    public async Task Me_ReturnsIdentityContext_WithoutFabricatingTenant()
    {
        var resp = await _client.SendAsync(Req("/api/me"));
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.TryGetProperty("userId", out _).Should().BeTrue();
        data.TryGetProperty("scopeLabel", out _).Should().BeTrue();
        data.TryGetProperty("finRoles", out _).Should().BeTrue();
    }
}
