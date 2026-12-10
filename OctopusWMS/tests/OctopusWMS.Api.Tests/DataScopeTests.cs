using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-40 数据隔离：用户范围解析、Me 返回范围、按货主过滤跨境库存。</summary>
public class DataScopeTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public DataScopeTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<(int Code, JsonElement Data)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(_json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"));
    }

    private HttpRequestMessage WithUser(HttpMethod method, string url, string userId)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("X-Test-UserId", userId);
        return req;
    }

    [Fact]
    public async Task Seed_HasScopes_ButAdminHasNone()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.UserScopes.Count().Should().BeGreaterThanOrEqualTo(2);
        db.UserScopes.Any(x => x.UmcUserId == 1).Should().BeFalse("admin 不配置 = 全量");
        db.UserScopes.Any(x => x.UmcUserId == 2 && x.OwnerId == 1).Should().BeTrue();
        db.UserScopes.Any(x => x.UmcUserId == 3 && x.OwnerId == 2).Should().BeTrue();
    }

    [Fact]
    public async Task Me_ReturnsScopeList()
    {
        var (code, data) = await Read(await _client.SendAsync(WithUser(HttpMethod.Get, "/api/me", "2")));
        code.Should().Be(200);
        var scopes = data.GetProperty("scopes").GetProperty("rows").EnumerateArray().ToList();
        scopes.Should().NotBeEmpty();
        scopes.Should().OnlyContain(x => x.GetProperty("umcUserId").GetInt64() == 2);
    }

    [Fact]
    public async Task ScopedUser_SeesOnlyAllowedOwners()
    {
        // 用户2 仅授权货主 1；用户1(admin) 无 scope 看全量
        var admin = await Read(await _client.SendAsync(WithUser(HttpMethod.Get, "/api/inventory/cross-border-view", "1")));
        var scoped = await Read(await _client.SendAsync(WithUser(HttpMethod.Get, "/api/inventory/cross-border-view", "2")));

        var adminRows = admin.Data.GetProperty("rows").EnumerateArray().ToList();
        var scopedRows = scoped.Data.GetProperty("rows").EnumerateArray().ToList();
        adminRows.Should().NotBeEmpty();
        scopedRows.Count.Should().BeLessThanOrEqualTo(adminRows.Count);
        // 在途行 ownerId=0（头程在途不属于具体货主库存），实际库存行必须都在授权货主内
        scopedRows.Select(x => x.GetProperty("ownerId").GetInt64())
            .Should().OnlyContain(x => x == 0 || x == 1);
        scopedRows.Count.Should().BeLessThan(adminRows.Count, "带 scope 的用户应看到更少的库存行");
    }

    [Fact]
    public async Task UpsertAndDeleteScope()
    {
        var (code, data) = await Read(await _client.PostAsJsonAsync("/api/permissions/scopes", new
        {
            umcUserId = 99, scopeType = "allow", ownerId = 1, countryCode = "DE",
        }));
        code.Should().Be(200);
        var id = data.GetProperty("scopeId").GetInt64();

        var (_, list) = await Read(await _client.GetAsync("/api/permissions/scopes?userId=99"));
        list.GetProperty("rows").EnumerateArray().Should().Contain(x => x.GetProperty("scopeId").GetInt64() == id);

        var (delCode, _) = await Read(await _client.DeleteAsync($"/api/permissions/scopes/{id}"));
        delCode.Should().Be(200);
    }

    [Fact]
    public async Task RejectsInvalidScopeType()
    {
        var (code, _) = await Read(await _client.PostAsJsonAsync("/api/permissions/scopes", new
        {
            umcUserId = 98, scopeType = "invalid", ownerId = 1,
        }));
        code.Should().Be(400);
    }

    [Fact]
    public async Task ScopeDiagnostics_IncludesUmcPolicy()
    {
        // V2：WMS 只读诊断的数据源已换成 UMC 真实策略（含字段权限）；
        // UMC 不可达时降级标注 unavailable，但响应结构不变。
        var resp = await _client.SendAsync(
            WithUser(HttpMethod.Get, "/api/inventory/cross-border-view", "2"));
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(_json))!;
        var scope = doc.RootElement.GetProperty("scope");
        scope.TryGetProperty("umc", out var umc).Should().BeTrue();
        umc.GetProperty("source").GetString().Should().Be("umc");
        umc.GetProperty("status").GetString().Should().NotBeNullOrEmpty();
    }
}
