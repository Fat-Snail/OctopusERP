using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace OctopusCRM.Api.Tests;

/// <summary>CRM 其余列表页 rules 白名单动态条件查询集成回归。</summary>
public class CrmDynamicFilterApiTests : IClassFixture<CrmTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CrmDynamicFilterApiTests(CrmTestFactory factory) => _client = factory.CreateClient();

    private async Task<JsonDocument> GetAsync(string url, string role = "editor")
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("X-Test-UserId", "1");
        req.Headers.Add("X-Test-Role", role);
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
    }

    private static string Rules(string field, string op, string value) =>
        Uri.EscapeDataString($$"""{"logic":"AND","rules":[{"field":"{{field}}","operator":"{{op}}","value":"{{value}}"}]}""");

    [Theory]
    [InlineData("/api/customer", "level", "A")]
    [InlineData("/api/customer", "customerName", "contains")]
    [InlineData("/api/lead", "stage", "new")]
    [InlineData("/api/inquiry", "status", "open")]
    [InlineData("/api/contract", "status", "draft")]
    public async Task PagedList_DynamicRules_ReturnsOnlyMatchingRows(string url, string field, string value)
    {
        var doc = await GetAsync(url + "?rules=" + Rules(field, "eq", value));
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows");
        foreach (var row in rows.EnumerateArray())
            row.GetProperty(field).GetString().Should().Be(value);
    }

    [Fact]
    public async Task CustomerList_DynamicRules_AndOrAndWhiteList()
    {
        var andRules = Uri.EscapeDataString("""
            {"logic":"AND","rules":[{"field":"level","operator":"eq","value":"A"},{"field":"status","operator":"neq","value":"closed"}]}
            """);
        var doc = await GetAsync("/api/customer?rules=" + andRules);
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows");
        foreach (var row in rows.EnumerateArray())
        {
            row.GetProperty("level").GetString().Should().Be("A");
            row.GetProperty("status").GetString().Should().NotBe("closed");
        }

        // 非法字段与非法运算符被忽略，结果应与无条件一致
        var baseline = await GetAsync("/api/customer");
        var ignored = await GetAsync("/api/customer?rules=" + Uri.EscapeDataString("""
            {"logic":"AND","rules":[{"field":"passwordHash","operator":"eq","value":"x"},
             {"field":"level","operator":"dropTable","value":"A"}]}
            """));
        ignored.RootElement.GetProperty("data").GetProperty("total").GetInt32()
            .Should().Be(baseline.RootElement.GetProperty("data").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task InquiryList_DynamicRules_CustomerNameLookup()
    {
        var rules = Uri.EscapeDataString("""
            {"logic":"AND","rules":[{"field":"customerName","operator":"contains","value":"不存在ZZZ"}]}
            """);
        var doc = await GetAsync("/api/inquiry?rules=" + rules);
        doc.RootElement.GetProperty("data").GetProperty("total").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task ReminderList_DynamicRules_FiltersByStatus()
    {
        var doc = await GetAsync("/api/follow-up-reminder?rules=" + Rules("status", "eq", "active"));
        var rows = doc.RootElement.GetProperty("data");
        foreach (var row in rows.EnumerateArray())
            row.GetProperty("status").GetString().Should().Be("active");
    }

    [Fact]
    public async Task FollowUpLog_DynamicRules_FiltersByChannel()
    {
        var doc = await GetAsync("/api/customer/follow-up-log?rules=" + Rules("channel", "eq", "wechat"), "admin");
        var rows = doc.RootElement.GetProperty("data");
        foreach (var row in rows.EnumerateArray())
            row.GetProperty("channel").GetString().Should().Be("wechat");
    }
}
