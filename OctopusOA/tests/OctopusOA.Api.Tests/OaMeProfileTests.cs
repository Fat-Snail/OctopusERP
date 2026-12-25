using System.Net;
using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace OctopusOA.Api.Tests;

/// <summary>/api/me 在保留原有 SyncUser 契约的基础上补充 UMC 租户/部门/数据范围且不伪造。</summary>
public class OaMeProfileTests(OATestFactory factory) : IClassFixture<OATestFactory>
{
    [Fact]
    public async Task GetMe_IncludesTenantFieldsWithoutFabrication()
    {
        var client = factory.CreateClient();
        var resp = await client.GetAsync("/api/me");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data");
        data.TryGetProperty("tenant", out _).Should().BeTrue();
        data.TryGetProperty("dept", out _).Should().BeTrue();
        data.TryGetProperty("scopeLabel", out _).Should().BeTrue();
        data.TryGetProperty("oaRoles", out _).Should().BeTrue();
        // UMC 不可达时租户为空字符串，不伪造租户名
        if (data.GetProperty("tenantId").ValueKind == JsonValueKind.Null)
            data.GetProperty("tenant").GetString().Should().BeEmpty();
    }
}
