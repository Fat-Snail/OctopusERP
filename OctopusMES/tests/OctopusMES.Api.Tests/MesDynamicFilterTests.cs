using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Text.Json;

namespace OctopusMES.Api.Tests;

/// <summary>MES 分页列表自定义筛选白名单规则与 /api/me 身份上下文。</summary>
public class MesDynamicFilterTests : IClassFixture<MesTestFactory>
{
    private readonly HttpClient _client;

    public MesDynamicFilterTests(MesTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static HttpRequestMessage Req(string url) =>
        new(HttpMethod.Get, url)
        {
            Headers = { { "X-Test-Role", "admin" }, { "X-Test-UserId", "1" } }
        };

    private async Task<(List<JsonElement> Rows, int Total, HttpStatusCode Status)> GetListAsync(string url, string rules)
    {
        var resp = await _client.SendAsync(Req(url + "&rules=" + Uri.EscapeDataString(rules)));
        if (!resp.IsSuccessStatusCode) return ([], 0, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data");
        return (data.GetProperty("rows").EnumerateArray().Select(e => e.Clone()).ToList(), data.GetProperty("total").GetInt32(), resp.StatusCode);
    }

    [Theory]
    [InlineData("/api/workorder?pageNum=1&pageSize=50")]
    [InlineData("/api/purchase?pageNum=1&pageSize=50")]
    [InlineData("/api/supplier?pageNum=1&pageSize=50")]
    public async Task Rules_UnknownFieldOrOperator_IsIgnored(string url)
    {
        var (_, all, _) = await GetListAsync(url, "{}");
        var (_, total, status) = await GetListAsync(url,
            """{"logic":"AND","rules":[{"field":"secretField","operator":"eq","value":"x"},{"field":"status","operator":"drop","value":"x"}]}""");
        status.Should().Be(HttpStatusCode.OK);
        total.Should().Be(all);
    }

    [Fact]
    public async Task SupplierRules_AndLogic_NarrowsRows()
    {
        var (rows, total, status) = await GetListAsync("/api/supplier?pageNum=1&pageSize=50",
            """{"logic":"AND","rules":[{"field":"status","operator":"eq","value":"active"}]}""");
        status.Should().Be(HttpStatusCode.OK);
        total.Should().Be(rows.Count);
        rows.Should().OnlyContain(r => r.GetProperty("status").GetString() == "active");
    }

    [Fact]
    public async Task Me_ReturnsIdentityContext()
    {
        var resp = await _client.SendAsync(Req("/api/me"));
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.TryGetProperty("userId", out _).Should().BeTrue();
        data.TryGetProperty("scopeLabel", out _).Should().BeTrue();
        data.TryGetProperty("mesRoles", out _).Should().BeTrue();
    }
}
