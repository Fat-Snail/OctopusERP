using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// 数据权限（Role.DataScope）回归。
/// 种子：admin(1) 全部；zhangsan(2) common=仅本人；lisi(3) common+editor → 本部门；
/// editor(5) editor → 本部门（行政部，仅自己）。
/// </summary>
public class DataScopeTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public DataScopeTests(TestWebApplicationFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<int> TotalUsers(long userId)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/system/user/list?pageNum=1&pageSize=100");
        req.Headers.Add("X-Test-UserId", userId.ToString());
        var resp = await _client.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("data").GetProperty("total").GetInt32();
    }

    [Fact]
    public async Task Admin_SeesAllUsers() => (await TotalUsers(1)).Should().BeGreaterThanOrEqualTo(6);

    [Fact]
    public async Task SelfScopeUser_SeesOnlySelf()
    {
        // zhangsan: common 角色 DataScope=4
        var total = await TotalUsers(2);
        total.Should().Be(1, "仅本人数据权限只能看到自己");
    }

    [Fact]
    public async Task DeptScopeUser_SeesOwnDeptMembers()
    {
        // lisi: common(4)+editor(3) 取最宽 → 本部门(技术部3)，成员为 zhangsan + lisi
        (await TotalUsers(3)).Should().Be(2);
    }

    [Fact]
    public async Task DeptScopeUser_CannotReadOutOfScopeUserDetail()
    {
        // editor(5) 在行政部，读用户1(总裁办)应被拒
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/system/user/1");
        req.Headers.Add("X-Test-UserId", "5");
        var resp = await _client.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(403);
    }

    [Fact]
    public async Task DeptTree_IsTrimmedByDataScope()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/system/dept/tree");
        req.Headers.Add("X-Test-UserId", "5"); // 行政部
        var resp = await _client.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);

        var names = new List<string>();
        void Walk(JsonElement e)
        {
            if (e.TryGetProperty("children", out var ch))
                foreach (var c in ch.EnumerateArray()) { names.Add(c.GetProperty("deptName").GetString()!); Walk(c); }
        }
        foreach (var root in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            names.Add(root.GetProperty("deptName").GetString()!);
            Walk(root);
        }

        names.Should().Contain("行政部");
        names.Should().Contain("章鱼科技有限公司"); // 祖先必须保留，否则树断链
        names.Should().NotContain("技术部");
        names.Should().NotContain("海星科技有限公司");
    }
}