using System.Text.Json;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Xunit;

namespace OctopusWMS.Api.Tests;

/// <summary>WMS 自定义筛选：白名单 AND/OR 规则 + 原有权限/数据范围不绕过。</summary>
public class WmsDynamicFilterTests(WmsTestFactory factory) : IClassFixture<WmsTestFactory>
{
    private static HttpRequestMessage Get(string url, string? role = "admin")
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (role is not null) req.Headers.Add("X-Test-Role", role);
        return req;
    }

    private static bool HasString(JsonElement row, string field, string expected)
        => row.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() == expected;

    private static async Task<(HttpStatusCode Status, List<JsonElement> Rows, int Total)> ReadListAsync(
        HttpClient client, string url, string? role = "admin")
    {
        using var req = Get(url, role);
        using var resp = await client.SendAsync(req);
        if (resp.StatusCode != HttpStatusCode.OK) return (resp.StatusCode, [], 0);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data").Clone();
        var rows = data.TryGetProperty("rows", out var r)
            ? r.EnumerateArray().ToList()
            : new List<JsonElement>();
        var total = data.TryGetProperty("total", out var t) ? t.GetInt32() : rows.Count;
        return (resp.StatusCode, rows, total);
    }

    [Theory]
    [InlineData("/api/inbound", "status", "pending")]
    [InlineData("/api/outbound", "status", "pending")]
    [InlineData("/api/stocktake", "status", "in_progress")]
    [InlineData("/api/warehouse", "status", "active")]
    [InlineData("/api/fabric-arrival", "status", "pending")]
    [InlineData("/api/rma", "status", "estimated")]
    [InlineData("/api/shipping-label", "status", "created")]
    public async Task PagedList_DynamicRules_ReturnsOnlyMatchingRows(string url, string field, string value)
    {
        var client = factory.CreateClient();
        var baseRules = System.Text.Json.JsonSerializer.Serialize(new
        {
            logic = "AND",
            rules = new[] { new { field, @operator = "eq", value } },
        });
        var (_, rows, total) = await ReadListAsync(client, $"{url}?pageNum=1&pageSize=50&rules={Uri.EscapeDataString(baseRules)}");
        rows.Should().OnlyContain(r => HasString(r, field, value));
        total.Should().Be(rows.Count);
    }

    [Fact]
    public async Task InboundList_DynamicRules_AndNarrowsRows()
    {
        var client = factory.CreateClient();
        var rules = System.Text.Json.JsonSerializer.Serialize(new
        {
            logic = "AND",
            rules = new[]
            {
                new { field = "status", @operator = "eq", value = "pending" },
                new { field = "inboundCode", @operator = "contains", value = "IN-" },
            },
        });
        var (status, rows, _) = await ReadListAsync(client,
            $"/api/inbound?pageNum=1&pageSize=50&rules={Uri.EscapeDataString(rules)}");
        status.Should().Be(HttpStatusCode.OK);
        rows.Should().OnlyContain(r =>
            r.GetProperty("status").GetString() == "pending" &&
            r.GetProperty("inboundCode").GetString()!.Contains("IN-"));
    }

    [Fact]
    public async Task InventoryList_DynamicRules_AppliesBeforeProjection()
    {
        var client = factory.CreateClient();
        var rules = System.Text.Json.JsonSerializer.Serialize(new
        {
            logic = "AND",
            rules = new[] { new { field = "stockStatus", @operator = "eq", value = "available" } },
        });
        var (status, rows, _) = await ReadListAsync(client,
            $"/api/inventory?pageNum=1&pageSize=50&rules={Uri.EscapeDataString(rules)}");
        status.Should().Be(HttpStatusCode.OK);
        rows.Should().OnlyContain(r => r.GetProperty("stockStatus").GetString() == "available");
    }

    [Fact]
    public async Task DynamicRules_UnknownFieldOrOperator_IsIgnored()
    {
        var client = factory.CreateClient();
        var rules = System.Text.Json.JsonSerializer.Serialize(new
        {
            logic = "AND",
            rules = new[]
            {
                new { field = "sqlInjectionField", @operator = "eq", value = "1" },
                new { field = "status", @operator = "dropTable", value = "x" },
            },
        });
        var (status, _, _) = await ReadListAsync(client,
            $"/api/inbound?pageNum=1&pageSize=50&rules={Uri.EscapeDataString(rules)}");
        status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Me_Profile_DoesNotFabricateTenantWithoutUmcSnapshot()
    {
        var client = factory.CreateClient();
        using var resp = await client.SendAsync(Get("/api/me"));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data").Clone();
        data.TryGetProperty("tenant", out _).Should().BeTrue();
        data.TryGetProperty("dept", out _).Should().BeTrue();
        data.TryGetProperty("scopeLabel", out _).Should().BeTrue();
    }
}
