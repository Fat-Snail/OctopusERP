using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>P1c：出库明细必须带 PLM SKU 业务键，且覆盖链路混装场景。</summary>
public class OutboundItemSkuCodeTests(WmsTestFactory factory) : IClassFixture<WmsTestFactory>
{
    [Fact]
    public void SeededItems_AllHaveSkuCode()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.OutboundItems.Should().NotBeEmpty();
        db.OutboundItems.Should().OnlyContain(x => !string.IsNullOrWhiteSpace(x.SkuCode));
    }

    [Fact]
    public void LinkedChainItems_MatchDemoScenarioLines()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var chain = DemoScenarioCatalog.Completed;
        var outbound = db.OutboundOrders.First(x => x.OutboundCode == DemoScenarioCatalog.OutboundCode(chain));
        var items = db.OutboundItems.Where(x => x.OutboundId == outbound.OutboundId).ToList();
        var expected = DemoScenarioCatalog.Lines(chain).Select(x => x.SkuCode).ToHashSet();
        items.Select(x => x.SkuCode).ToHashSet().Should().BeEquivalentTo(expected);
        items.Should().HaveCount(expected.Count);
    }

    [Fact]
    public async Task OutboundDetail_ApiExposesSkuCode()
    {
        var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var outbound = db.OutboundOrders.First(x => x.OutboundCode == DemoScenarioCatalog.OutboundCode(DemoScenarioCatalog.Completed));

        var resp = await client.GetAsync($"/api/outbound/{outbound.OutboundId}");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await resp.Content.ReadFromJsonAsync<JsonDocument>();
        json.Should().NotBeNull();
        var raw = json!.RootElement.GetProperty("data").GetRawText();
        // 明细 DTO 暴露 SKU（字段名 skuCode / sku 均可接受）
        raw.Should().Contain("TS-RED-M");
    }
}
