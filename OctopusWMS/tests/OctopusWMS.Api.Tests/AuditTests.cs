using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-39 审计与域事件：审计落库、脱敏、域事件登记与关闭。</summary>
public class AuditTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public AuditTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<(int Code, JsonElement Data)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(_json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"));
    }

    [Fact]
    public async Task Seed_HasAuditAndDomainEvents()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.AuditEvents.Count().Should().BeGreaterThan(0);
        db.DomainEvents.Count().Should().BeGreaterThan(0);
        db.AuditEvents.Should().OnlyContain(x => !x.Params.Contains("ciphertext") && x.TraceId.Length >= 0);
    }

    [Fact]
    public async Task QueryAudit_ReturnsRows_AndFilters()
    {
        var (code, data) = await Read(await _client.GetAsync("/api/audit/events"));
        code.Should().Be(200);
        data.GetProperty("rows").EnumerateArray().Should().NotBeEmpty();

        var (_, filtered) = await Read(await _client.GetAsync("/api/audit/events?userId=demo"));
        filtered.GetProperty("rows").EnumerateArray().Should().OnlyContain(x => x.GetProperty("userId").GetString() == "demo");
    }

    [Fact]
    public async Task OperationLog_WritesAuditToDb()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var before = db.AuditEvents.Count();

        await _client.PostAsJsonAsync("/api/outbound", new
        {
            warehouseId = 1L, outboundType = "sales", recipient = "审计测试", shipAddress = "测试地址",
        });

        db.AuditEvents.Count().Should().BeGreaterThan(before);
    }

    [Fact]
    public async Task DomainEvent_RaiseAndClose()
    {
        var (code, data) = await Read(await _client.PostAsJsonAsync("/api/audit/domain-events", new
        {
            eventType = "oversell", refType = "OUTBOUND", refNo = "AUDIT-TEST-OVERSELL",
            severity = "critical", payload = new { qty = -1 },
        }));
        code.Should().Be(200);
        var id = data.GetProperty("eventId").GetInt64();

        var (_, open) = await Read(await _client.GetAsync("/api/audit/domain-events?eventType=oversell&status=open"));
        open.GetProperty("rows").EnumerateArray().Should().Contain(x => x.GetProperty("eventId").GetInt64() == id);

        var (closeCode, _) = await Read(await _client.PostAsJsonAsync($"/api/audit/domain-events/{id}/close", new { note = "已处理" }));
        closeCode.Should().Be(200);
        var (_, closed) = await Read(await _client.GetAsync("/api/audit/domain-events?eventType=oversell&status=closed"));
        closed.GetProperty("rows").EnumerateArray().Should().Contain(x => x.GetProperty("eventId").GetInt64() == id);
    }

    [Fact]
    public async Task Audit_MasksSensitiveParams()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var seed = db.AuditEvents.FirstOrDefault(x => x.Operation == "演示-出库复核");
        seed.Should().NotBeNull();
        seed!.Params.Should().Contain("***");
    }
}
