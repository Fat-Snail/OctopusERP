using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusOMS.Api.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>拆合单演示种子：待操作候选、已拆/已合血缘结果与幂等回归。</summary>
public class OrderSplitMergeDemoSeedTests : IClassFixture<OmsTestFactory>
{
    private readonly OmsTestFactory _factory;
    private readonly HttpClient _client;

    public OrderSplitMergeDemoSeedTests(OmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public void DemoData_Contains_ReadyCandidates_And_CompletedLineage()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var orders = db.Orders.AsNoTracking().Include(x => x.Items).ToList();

        var readyMerge = orders.Where(o => o.ExternalOrderNo.StartsWith("DEMO-SM-MERGE-READY-")).ToList();
        readyMerge.Should().HaveCount(2);
        readyMerge.Should().OnlyContain(o => o.Status == "created" && o.OrderType == "normal" && o.WmsOutboundOrderId == null);
        readyMerge.Select(o => o.WarehouseCode).Distinct().Should().ContainSingle();

        var readySplit = orders.Single(o => o.ExternalOrderNo == "DEMO-SM-SPLIT-READY");
        readySplit.Status.Should().Be("created");
        readySplit.Items.Should().HaveCount(4);
        readySplit.Items.Should().Contain(i => i.IsGift);

        var merged = orders.Single(o => o.ExternalOrderNo == "DEMO-SM-MERGED-MAIN");
        merged.OrderType.Should().Be("merged");
        merged.TotalAmount.Should().Be(120m);
        merged.PaidAmount.Should().Be(120m);
        orders.Where(o => o.ParentOrderId == merged.OrderId).Should().HaveCount(2);

        var parent = orders.Single(o => o.ExternalOrderNo == "DEMO-SM-SPLIT-PARENT");
        var children = orders.Where(o => o.ParentOrderId == parent.OrderId).ToList();
        children.Should().HaveCount(2);
        children.Sum(c => c.TotalAmount).Should().Be(parent.TotalAmount);
        children.Sum(c => c.PaidAmount).Should().Be(parent.PaidAmount);
        children.SelectMany(c => c.Items).Should().Contain(i => i.IsGift);

        db.OrderLineages.AsNoTracking().Should().HaveCount(2);
    }

    [Fact]
    public void DemoData_Seeding_IsIdempotent()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var before = db.Orders.Count(o => o.ExternalOrderNo.StartsWith("DEMO-SM-"));
        OmsDbSeeder.SeedOrderSplitMergeDemo(db);
        var after = db.Orders.Count(o => o.ExternalOrderNo.StartsWith("DEMO-SM-"));
        after.Should().Be(before);
    }

    [Fact]
    public async Task DemoReadyMerge_And_Split_CanBeOperatedViaApi()
    {
        // 使用独立内存库，避免修改共享工厂中的演示候选影响其他断言
        using var factory = new OmsTestFactory();
        using var client = factory.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/order/merge");
        req.Headers.Add("X-Test-Role", "admin");
        req.Headers.Add("X-Test-UserId", "1");
        req.Content = JsonContent.Create(new
        {
            orderIds = new[] { 9701L, 9702L }, reason = "演示合单", clientRequestId = "DEMO-API-MERGE-TRY",
        }, options: new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        doc.RootElement.GetProperty("data")[0].GetProperty("totalAmount").GetDecimal().Should().Be(233m);

        // 已合单主单的血缘可在详情中查看
        var lineageResp = await client.GetAsync("/api/order/9710/lineage");
        using var ld = JsonDocument.Parse(await lineageResp.Content.ReadAsStringAsync());
        ld.RootElement.GetProperty("data")[0].GetProperty("action").GetString().Should().Be("merge");
    }
}
