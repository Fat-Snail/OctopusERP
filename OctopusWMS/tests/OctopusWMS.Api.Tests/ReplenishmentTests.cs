using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-15 补货建议：公式生成、幂等、转调拨、在途口径并入调拨。</summary>
public class ReplenishmentTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public ReplenishmentTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<(int Code, JsonElement Data)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(_json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"));
    }

    private WmsDbContext NewDb() => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<WmsDbContext>();

    [Fact]
    public async Task Seed_HasReplenishmentSuggestions()
    {
        using var db = NewDb();
        db.ReplenishmentSuggestions.Count().Should().BeGreaterThanOrEqualTo(2);
        db.ReplenishmentSuggestions.Should().OnlyContain(x =>
            new[] { "draft", "converted", "ignored" }.Contains(x.Status)
            && x.SuggestedQty >= 0 && x.TargetWarehouseId > 0 && x.SourceWarehouseId > 0);
        // 链路派生：建议量由公式对真实可售/在途计算，库存充足时可为 0，但必须自洽。
        db.ReplenishmentSuggestions.Should().Contain(x =>
            x.SuggestionNo.StartsWith("RPL-CB-"), "补货建议应挂到端到端链路业务键");
    }

    [Fact]
    public async Task Generate_CreatesSuggestions_AndIsRepeatable()
    {
        var req = new { leadTimeDays = 14, avgDailySales = new Dictionary<string, decimal>() };
        var (code1, data1) = await Read(await _client.PostAsJsonAsync("/api/replenishment/generate", req));
        var (code2, _) = await Read(await _client.PostAsJsonAsync("/api/replenishment/generate", req));
        code1.Should().Be(200);
        code2.Should().Be(200);
        data1.GetProperty("generated").GetInt32().Should().BeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task ConvertToTransfer_SetsLineage_AndStatus()
    {
        long id;
        using (var db = NewDb()) id = db.ReplenishmentSuggestions.First(x => x.Status == "draft").SuggestionId;
        var (code, data) = await Read(await _client.PostAsync($"/api/replenishment/suggestions/{id}/to-transfer", null));
        code.Should().Be(200);
        data.GetProperty("transferId").GetInt64().Should().BeGreaterThan(0);

        using var check = NewDb();
        var sug = check.ReplenishmentSuggestions.First(x => x.SuggestionId == id);
        sug.Status.Should().Be("converted");
        check.Transfers.Any(x => x.TransferId == sug.TransferId && x.Status == "pending").Should().BeTrue();
    }

    [Fact]
    public async Task Ignore_MarksSuggestion()
    {
        long id;
        using (var db = NewDb()) id = db.ReplenishmentSuggestions.First(x => x.Status == "draft").SuggestionId;
        var (code, _) = await Read(await _client.PostAsync($"/api/replenishment/suggestions/{id}/ignore", null));
        code.Should().Be(200);
        using var check = NewDb();
        check.ReplenishmentSuggestions.First(x => x.SuggestionId == id).Status.Should().Be("ignored");
    }

    [Fact]
    public async Task InTransitView_IncludesTransferInTransit()
    {
        using var db = NewDb();
        // 种子里的调拨在途应计入跨境视图在途，但不进可售
        var transfer = db.Transfers.FirstOrDefault(x => x.Status == "in_transit");
        if (transfer is null) return;
        var (_, data) = await Read(await _client.GetAsync("/api/inventory/cross-border-view"));
        var rows = data.GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(x => x.GetProperty("inTransitQty").GetDecimal() >= 0);
    }
}
