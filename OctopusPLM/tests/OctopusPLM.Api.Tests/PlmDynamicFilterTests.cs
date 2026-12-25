using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace OctopusPLM.Api.Tests;

/// <summary>PLM 自定义筛选白名单 / 运算符契约测试</summary>
public class PlmDynamicFilterTests : IClassFixture<PlmTestFactory>
{
    private readonly HttpClient _client;

    public PlmDynamicFilterTests(PlmTestFactory factory)
    {
        _client = factory.CreateClient();
        _client.DefaultRequestHeaders.Add("X-Test-UserId", "1");
    }

    private static string Rules(string field, string op, string? value = null, string logic = "AND")
        => JsonSerializer.Serialize(new
        {
            logic,
            rules = new[] { new { field, @operator = op, value, valueTo = (string?)null } }
        });

    private async Task<JsonElement> GetListAsync(string path)
    {
        var res = await _client.GetAsync(path);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("code").GetInt32().Should().Be(200);
        return json.GetProperty("data");
    }

    [Fact]
    public async Task ProductList_WithContainsRule_FiltersServerSide()
    {
        var data = await GetListAsync("/api/product/list?size=100&rules=" + Uri.EscapeDataString(Rules("productName", "contains", "iPhone")));
        var rows = data.GetProperty("rows");
        rows.GetArrayLength().Should().Be(1);
        rows[0].GetProperty("productName").GetString().Should().Be("iPhone 15 Pro");
    }

    [Fact]
    public async Task ProductList_WithNotContainsRule_TreatsNullAsMatch()
    {
        var data = await GetListAsync("/api/product/list?size=100&rules=" + Uri.EscapeDataString(Rules("sourceChannel", "notContains", "1688")));
        var rows = data.GetProperty("rows");
        rows.GetArrayLength().Should().BeGreaterThan(0);
        rows.EnumerateArray().Should().OnlyContain(r =>
            !r.GetProperty("sourceChannel").ValueKind.ToString().Equals("String", StringComparison.OrdinalIgnoreCase)
            || !r.GetProperty("sourceChannel").GetString()!.Contains("1688"));
    }

    [Fact]
    public async Task ProductList_WithUnknownField_IgnoresRule()
    {
        var all = await GetListAsync("/api/product/list?size=100");
        var filtered = await GetListAsync("/api/product/list?size=100&rules=" + Uri.EscapeDataString(Rules("passwordHash", "eq", "x")));
        filtered.GetProperty("total").GetInt32().Should().Be(all.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Materials_WithStatusRule_FiltersServerSide()
    {
        var data = await GetListAsync("/api/materials?pageSize=100&rules=" + Uri.EscapeDataString(Rules("status", "eq", "active")));
        var rows = data.GetProperty("rows");
        rows.GetArrayLength().Should().BeGreaterThan(0);
        rows.EnumerateArray().Should().OnlyContain(r => r.GetProperty("status").GetString() == "active");
        data.GetProperty("total").GetInt32().Should().Be(rows.GetArrayLength());
    }

    [Fact]
    public async Task Materials_WithInvalidOperator_IgnoresRule()
    {
        var all = await GetListAsync("/api/materials?pageSize=100");
        var filtered = await GetListAsync("/api/materials?pageSize=100&rules=" + Uri.EscapeDataString(Rules("materialCode", "between", "A", "OR")));
        filtered.GetProperty("total").GetInt32().Should().Be(all.GetProperty("total").GetInt32());
    }
}
