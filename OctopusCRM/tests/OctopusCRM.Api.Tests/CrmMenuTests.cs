using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Text.Json;

namespace OctopusCRM.Api.Tests;

/// <summary>MENU_UPGRADE_PLAN P2 — CRM my-menus 端点：UMC 不可达时回退本地清单。</summary>
public class CrmMenuTests : IClassFixture<CrmTestFactory>
{
    private readonly HttpClient _client;

    public CrmMenuTests(CrmTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task MyMenus_ReturnsOk_WithSource()
    {
        var resp = await _client.GetAsync("/api/crm/my-menus");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<JsonElement>();
        doc.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.GetProperty("data");
        data.GetProperty("source").GetString().Should().BeOneOf("umc", "local", "anonymous");
        data.GetProperty("menus").GetArrayLength().Should().BeGreaterThanOrEqualTo(0);
    }
}
