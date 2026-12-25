using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>自定义筛选白名单规则与 /api/me 身份上下文。</summary>
public class OmsDynamicFilterTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;

    public OmsDynamicFilterTests(OmsTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<(List<JsonElement> Rows, int Total, HttpStatusCode Status)> GetOrdersAsync(string rules)
    {
        var resp = await _client.GetAsync("/api/order?pageNum=1&pageSize=50&rules=" + Uri.EscapeDataString(rules));
        if (!resp.IsSuccessStatusCode) return ([], 0, resp.StatusCode);
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data");
        return (data.GetProperty("rows").EnumerateArray().ToList(), data.GetProperty("total").GetInt32(), resp.StatusCode);
    }

    [Fact]
    public async Task Rules_AndLogic_NarrowsOrders()
    {
        var (_, all, _) = await GetOrdersAsync("{}");
        all.Should().BeGreaterThan(0);

        var (rows, total, status) = await GetOrdersAsync(
            """{"logic":"AND","rules":[{"field":"status","operator":"eq","value":"created"}]}""");
        status.Should().Be(HttpStatusCode.OK);
        total.Should().BeLessThan(all);
        rows.Should().OnlyContain(r => r.GetProperty("status").GetString() == "created");
    }

    [Fact]
    public async Task Rules_OrLogic_CombinesConditions()
    {
        var (rows, total, status) = await GetOrdersAsync(
            """{"logic":"OR","rules":[{"field":"status","operator":"eq","value":"created"},{"field":"status","operator":"eq","value":"completed"}]}""");
        status.Should().Be(HttpStatusCode.OK);
        total.Should().Be(rows.Count);
        rows.Should().OnlyContain(r => r.GetProperty("status").GetString() == "created" || r.GetProperty("status").GetString() == "completed");
    }

    [Fact]
    public async Task Rules_UnknownFieldOrOperator_IsIgnored()
    {
        var (_, all, _) = await GetOrdersAsync("{}");
        var (_, total, status) = await GetOrdersAsync(
            """{"logic":"AND","rules":[{"field":"passwordHash","operator":"eq","value":"x"},{"field":"status","operator":"drop","value":"x"}]}""");
        status.Should().Be(HttpStatusCode.OK);
        total.Should().Be(all);
    }

    [Fact]
    public async Task Me_ReturnsIdentityContext_WithoutFabricatingTenant()
    {
        var resp = await _client.GetAsync("/api/me");
        resp.EnsureSuccessStatusCode();
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.TryGetProperty("userId", out _).Should().BeTrue();
        data.TryGetProperty("scopeLabel", out _).Should().BeTrue();
        data.TryGetProperty("omsRoles", out _).Should().BeTrue();
    }
}
