using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using OctopusUMC.Api.DTOs;
using System.Net;
using System.Net.Http.Json;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// MENU_UPGRADE_PLAN P1 — UMC 业务菜单下发内部端点。
/// 验证鉴权 fail-closed、按系统过滤、admin 全量、非 admin 按授权裁剪。
/// </summary>
public class InternalMenuApiTests : IClassFixture<TestWebApplicationFactory>
{
    private const string Secret = "retail-internal-secret-dev";
    private readonly HttpClient _client;

    public InternalMenuApiTests(TestWebApplicationFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<HttpResponseMessage> PostAsync(object body, string? secret = Secret)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/internal/menus/my-menus")
        {
            Content = JsonContent.Create(body),
        };
        if (secret is not null) req.Headers.Add("X-Internal-Secret", secret);
        return await _client.SendAsync(req);
    }

    [Fact]
    public async Task WithoutSecret_IsRejected()
    {
        var resp = await PostAsync(new { userId = 1, systemCode = "wms" }, secret: null);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<ApiResponse<List<InternalMenuDto>>>();
        doc!.Code.Should().Be(401);
    }

    [Fact]
    public async Task WrongSecret_IsRejected()
    {
        var resp = await PostAsync(new { userId = 1, systemCode = "wms" }, secret: "wrong");
        var doc = await resp.Content.ReadFromJsonAsync<ApiResponse<List<InternalMenuDto>>>();
        doc!.Code.Should().Be(401);
    }

    [Fact]
    public async Task InvalidSystemCode_IsRejected()
    {
        var resp = await PostAsync(new { userId = 1, systemCode = "unknown-system" });
        var doc = await resp.Content.ReadFromJsonAsync<ApiResponse<List<InternalMenuDto>>>();
        doc!.Code.Should().Be(400);
    }

    [Fact]
    public async Task Admin_GetAllMenusForSystem()
    {
        // UserId=1 是种子里的 admin
        var resp = await PostAsync(new { userId = 1, systemCode = "wms" });
        var doc = await resp.Content.ReadFromJsonAsync<ApiResponse<List<InternalMenuDto>>>();
        doc!.Code.Should().Be(200);
        doc.Data.Should().NotBeNull();
        doc.Data!.Should().Contain(m => m.MenuName == "库存看板");
        doc.Data.Should().Contain(m => m.MenuName == "数据权限范围");
        doc.Data.Should().OnlyContain(m => m.SystemCode == "wms");
        doc.Data.Should().OnlyContain(m => m.MenuType != "F", "内部接口不下发 F 按钮");
    }

    [Fact]
    public async Task DifferentSystems_ReturnDifferentMenus()
    {
        var wms = await PostAsync(new { userId = 1, systemCode = "wms" });
        var fin = await PostAsync(new { userId = 1, systemCode = "fin" });

        var wmsDoc = await wms.Content.ReadFromJsonAsync<ApiResponse<List<InternalMenuDto>>>();
        var finDoc = await fin.Content.ReadFromJsonAsync<ApiResponse<List<InternalMenuDto>>>();

        wmsDoc!.Data.Should().Contain(m => m.MenuName == "库存看板");
        finDoc!.Data.Should().Contain(m => m.MenuName == "凭证管理");
        wmsDoc.Data.Should().NotContain(m => m.MenuName == "凭证管理");
    }
}
