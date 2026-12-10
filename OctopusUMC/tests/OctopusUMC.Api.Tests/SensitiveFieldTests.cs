using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OctopusUMC.Api.Services;
using System.Security.Claims;
using System.Text.Json;

namespace OctopusUMC.Api.Tests;

/// <summary>字段级权限：列表/详情/导出共用的敏感字段脱敏策略。</summary>
public class SensitiveFieldTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client;
    private readonly TestWebApplicationFactory _factory;

    public SensitiveFieldTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<JsonElement> GetUserAs(long callerId, long targetId)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"/api/system/user/{targetId}");
        req.Headers.Add("X-Test-UserId", callerId.ToString());
        var resp = await _client.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200, body);
        return doc.RootElement.GetProperty("data").Clone();
    }

    [Fact]
    public async Task Admin_SeesFullSensitiveFields()
    {
        var data = await GetUserAs(1, 5);
        data.GetProperty("email").GetString().Should().Be("editor@octopus.com");
        data.GetProperty("phoneNumber").GetString().Should().Be("13800000005");
    }

    [Fact]
    public async Task Editor_SeesMaskedSensitiveFieldsOnSelf()
    {
        var data = await GetUserAs(5, 5);
        data.GetProperty("email").GetString().Should().Be("e****@octopus.com");
        data.GetProperty("phoneNumber").GetString().Should().Be("138****0005");
    }

    [Fact]
    public async Task List_UsesSameMaskingPolicy()
    {
        var adminResp = await _client.GetAsync("/api/system/user/list?pageSize=100&userName=editor");
        var adminBody = await adminResp.Content.ReadAsStringAsync();
        using var adminDoc = JsonDocument.Parse(adminBody);
        var adminRow = adminDoc.RootElement.GetProperty("data").GetProperty("rows")[0];
        adminRow.GetProperty("email").GetString().Should().Be("editor@octopus.com");

        var req = new HttpRequestMessage(HttpMethod.Get, "/api/system/user/list?pageSize=100");
        req.Headers.Add("X-Test-UserId", "5");
        var resp = await _client.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        var self = rows.Single(r => r.GetProperty("userName").GetString() == "editor");
        self.GetProperty("email").GetString().Should().Be("e****@octopus.com");
        self.GetProperty("phoneNumber").GetString().Should().Be("138****0005");
    }

    [Fact]
    public void Service_MasksByPermissionClaim()
    {
        using var scope = _factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<SensitiveFieldService>();

        var wildcard = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("permission", "*:*:*") }, "test"));
        var granted = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim("permission", SensitiveFieldService.ViewSensitivePermission) }, "test"));
        var plain = new ClaimsPrincipal(new ClaimsIdentity(Array.Empty<Claim>(), "test"));

        svc.CanViewSensitive(wildcard).Should().BeTrue();
        svc.CanViewSensitive(granted).Should().BeTrue();
        svc.CanViewSensitive(plain).Should().BeFalse();

        svc.MaskEmail("editor@octopus.com", wildcard).Should().Be("editor@octopus.com");
        svc.MaskEmail("editor@octopus.com", granted).Should().Be("editor@octopus.com");
        svc.MaskEmail("editor@octopus.com", plain).Should().Be("e****@octopus.com");
        svc.MaskPhone("13800000005", plain).Should().Be("138****0005");
        svc.MaskKcSub("abc-123", plain).Should().Be(SensitiveFieldService.Mask);
        svc.MaskKcSub("abc-123", wildcard).Should().Be("abc-123");
    }
}
