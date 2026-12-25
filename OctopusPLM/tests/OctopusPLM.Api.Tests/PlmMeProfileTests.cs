using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace OctopusPLM.Api.Tests;

/// <summary>/api/me 保留原 SyncUser 契约并增量返回 UMC 租户上下文</summary>
public class PlmMeProfileTests : IClassFixture<PlmTestFactory>
{
    private readonly HttpClient _client;

    public PlmMeProfileTests(PlmTestFactory factory)
    {
        _client = factory.CreateClient();
        _client.DefaultRequestHeaders.Add("X-Test-UserId", "1");
    }

    [Fact]
    public async Task Me_ReturnsLegacySyncUserFieldsAndTenantContext()
    {
        var res = await _client.GetAsync("/api/me");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");

        data.GetProperty("userName").GetString().Should().Be("admin");
        data.GetProperty("umcUserId").GetInt32().Should().Be(1);

        // UMC 在测试环境不可达时留空，不伪造租户
        data.TryGetProperty("tenantId", out var tenantId).Should().BeTrue();
        tenantId.ValueKind.Should().BeOneOf(JsonValueKind.Null, JsonValueKind.Number);
        data.GetProperty("tenant").ValueKind.Should().BeOneOf(JsonValueKind.Null, JsonValueKind.String);
        data.GetProperty("scopeLabel").GetString().Should().Be("全局管理员");
        data.GetProperty("plmRoles").GetArrayLength().Should().BeGreaterThan(0);
    }
}
