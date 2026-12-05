using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-24 出库前拦截 / 合拆单：hold/release/cancel/改址、合单拆单血缘、拦截流水。</summary>
public class OutboundInterceptTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public OutboundInterceptTests(WmsTestFactory factory)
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

    private static long CreatePendingOutbound(WmsDbContext db, string code, long whId, int itemCount = 2)
    {
        var o = new WmsOutboundOrder
        {
            OutboundCode = code, OutboundType = "sales", WarehouseId = whId,
            Status = "pending", Recipient = "拦截测试", ShipAddress = "原始地址", CreatedBy = 1, CreatedAt = DateTime.UtcNow,
        };
        db.OutboundOrders.Add(o);
        db.SaveChanges();
        for (var i = 0; i < itemCount; i++)
            db.OutboundItems.Add(new WmsOutboundItem
            {
                OutboundId = o.OutboundId, PlmProductId = i + 100,
                ProductName = $"测试商品{i}", RequestedQty = 1,
            });
        db.SaveChanges();
        return o.OutboundId;
    }

    [Fact]
    public async Task Seed_HasHeldOutbound_AndInterceptLog()
    {
        using var db = NewDb();
        var held = db.OutboundOrders.First(x => x.OutboundCode == "OUT-DEMO-HOLD-0001");
        held.HoldStatus.Should().Be("held");
        db.OutboundIntercepts.Any(x => x.OutboundId == held.OutboundId && x.Type == "hold").Should().BeTrue();
    }

    [Fact]
    public async Task Hold_ThenShipRejected_ThenRelease()
    {
        long id;
        using (var db = NewDb()) id = CreatePendingOutbound(db, $"OUT-INT-HOLD-{Guid.NewGuid():N}", 1);
        var (holdCode, _) = await Read(await _client.PutAsJsonAsync($"/api/outbound/{id}/hold", new { reason = "风控拦截" }));
        holdCode.Should().Be(200);
        using (var db = NewDb()) db.OutboundOrders.First(x => x.OutboundId == id).HoldStatus.Should().Be("held");

        var shipResp = await _client.PutAsync($"/api/outbound/{id}/ship", null);
        (await shipResp.Content.ReadFromJsonAsync<JsonDocument>(_json))!.RootElement
            .GetProperty("code").GetInt32().Should().Be(400, "被拦截的出库单禁止发货");

        var (relCode, _) = await Read(await _client.PutAsync($"/api/outbound/{id}/release", null));
        relCode.Should().Be(200);
        using (var db2 = NewDb()) db2.OutboundOrders.First(x => x.OutboundId == id).HoldStatus.Should().Be("none");
    }

    [Fact]
    public async Task ChangeAddress_KeepsOriginal_AndLogs()
    {
        long id;
        using (var db = NewDb()) id = CreatePendingOutbound(db, $"OUT-INT-ADDR-{Guid.NewGuid():N}", 1);
        var (code, _) = await Read(await _client.PutAsJsonAsync($"/api/outbound/{id}/change-address", new { address = "新地址 DE-1" }));
        code.Should().Be(200);
        using var check = NewDb();
        var o = check.OutboundOrders.First(x => x.OutboundId == id);
        o.OriginalShipAddress.Should().Be("原始地址");
        using var changeDoc = JsonDocument.Parse(o.AddressChangeJson!);
        changeDoc.RootElement.GetProperty("to").GetString().Should().Be("新地址 DE-1");
        check.OutboundIntercepts.Any(x => x.OutboundId == id && x.Type == "address_change").Should().BeTrue();
    }

    [Fact]
    public async Task Merge_And_Split_KeepLineage()
    {
        long a, b;
        using (var db = NewDb())
        {
            a = CreatePendingOutbound(db, $"OUT-INT-MERGE-A-{Guid.NewGuid():N}", 1);
            b = CreatePendingOutbound(db, $"OUT-INT-MERGE-B-{Guid.NewGuid():N}", 1);
        }
        var (mergeCode, merged) = await Read(await _client.PostAsJsonAsync("/api/outbound/merge", new { ids = new[] { a, b } }));
        mergeCode.Should().Be(200);
        var mergedId = merged.GetProperty("outboundId").GetInt64();
        using (var db = NewDb())
        {
            db.OutboundOrders.First(x => x.OutboundId == a).Status.Should().Be("cancelled");
            db.OutboundOrders.First(x => x.OutboundId == b).Status.Should().Be("cancelled");
            db.OutboundOrders.First(x => x.OutboundId == mergedId).MergedFromOutboundId.Should().Be(a);
        }

        long splitSource;
        using (var db = NewDb()) splitSource = CreatePendingOutbound(db, $"OUT-INT-SPLIT-{Guid.NewGuid():N}", 1, 2);
        var (splitCode, _) = await Read(await _client.PostAsync($"/api/outbound/{splitSource}/split", null));
        splitCode.Should().Be(200);
        using var check = NewDb();
        check.OutboundOrders.Count(x => x.SplitGroup != null && x.OutboundId != splitSource).Should().BeGreaterThanOrEqualTo(2);
        check.OutboundOrders.First(x => x.OutboundId == splitSource).Status.Should().Be("cancelled");
    }

    [Fact]
    public async Task Cancel_RejectsShipped()
    {
        long id;
        using (var db = NewDb())
        {
            id = CreatePendingOutbound(db, $"OUT-INT-CXL-{Guid.NewGuid():N}", 1, 1);
            db.OutboundOrders.First(x => x.OutboundId == id).Status = "shipped";
            db.SaveChanges();
        }
        var (code, _) = await Read(await _client.PutAsJsonAsync($"/api/outbound/{id}/cancel", new { reason = "测试" }));
        code.Should().Be(400);
    }
}
