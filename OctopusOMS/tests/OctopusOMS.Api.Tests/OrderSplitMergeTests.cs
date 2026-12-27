using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusOMS.Api.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>
/// 订单层人工拆合单（P0-P3）端到端回归：边界、守恒、幂等、血缘与数据范围。
/// </summary>
public class OrderSplitMergeTests : IClassFixture<OmsTestFactory>
{
    private readonly OmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public OrderSplitMergeTests(OmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private static HttpRequestMessage Req(HttpMethod m, string url, string? role = "admin", string? userId = "1", object? body = null)
    {
        var req = new HttpRequestMessage(m, url);
        if (userId is not null) req.Headers.Add("X-Test-UserId", userId);
        if (role is not null) req.Headers.Add("X-Test-Role", role);
        if (body is not null) req.Content = JsonContent.Create(body, options: Json);
        return req;
    }

    private static JsonDocument Doc(HttpResponseMessage r) =>
        JsonDocument.Parse(r.Content.ReadAsStringAsync().GetAwaiter().GetResult());

    private long CreateOrder(string tag, string status = "created", decimal paid = 0,
        string? warehouse = "WH-SH-01", long createdBy = 1, params (string sku, int qty, decimal price, bool gift)[] items)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var now = DateTime.UtcNow;
        var o = new OmsOrder
        {
            OrderNo = $"OMS-SM-{tag}-{Guid.NewGuid():N}"[..24],
            ShopId = 1, ChannelId = 1,
            ExternalOrderNo = $"SM-{tag}-{Guid.NewGuid():N}"[..28],
            CustomerName = "拆合单测试买家",
            CustomerPhone = "13900001111",
            ShipAddress = "上海市浦东新区芳甸路 1099 号",
            Currency = "CNY", Status = status, PaidAmount = paid,
            WarehouseCode = warehouse,
            OrderDate = now, PaidAt = status == "paid" ? now : null,
            CreatedBy = createdBy, CreatedAt = now, UpdatedAt = now,
        };
        foreach (var (sku, qty, price, gift) in items)
            o.Items.Add(new OmsOrderItem
            {
                ChannelSkuCode = sku, ProductName = sku, Quantity = qty,
                UnitPrice = price, Amount = gift ? 0 : qty * price, IsGift = gift,
            });
        o.TotalAmount = o.Items.Where(i => !i.IsGift).Sum(i => i.Amount);
        db.Orders.Add(o);
        db.SaveChanges();
        return o.OrderId;
    }

    private static OmsOrder Load(long id, OmsDbContext db) =>
        db.Orders.AsNoTracking().Include(x => x.Items).First(x => x.OrderId == id);

    [Fact]
    public async Task Merge_ConservesSkuAndAmount_WritesLineage_AndIsIdempotent()
    {
        var a = CreateOrder("MA", "paid", 100m, items: new[] { ("SKU-A", 2, 30m, false), ("SKU-B", 1, 40m, false) });
        var b = CreateOrder("MB", "paid", 100m, items: new[] { ("SKU-A", 1, 30m, false), ("GIFT-1", 1, 0m, true) });
        var request = new { orderIds = new[] { a, b }, reason = "同买家合单", clientRequestId = "SM-MERGE-1" };

        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/order/merge", body: request));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = Doc(resp);
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200, doc.RootElement.GetProperty("msg").GetString());
        var result = doc.RootElement.GetProperty("data").EnumerateArray().ToList();
        result.Should().HaveCount(1);
        var mainId = result[0].GetProperty("orderId").GetInt64();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
            var main = Load(mainId, db);
            var source = Load(a == mainId ? b : a, db);
            main.TotalAmount.Should().Be(130m);
            main.PaidAmount.Should().Be(200m);
            main.OrderType.Should().Be("merged");
            main.Items.Single(i => i.ChannelSkuCode == "SKU-A").Quantity.Should().Be(3);
            main.Items.Should().Contain(i => i.ChannelSkuCode == "GIFT-1" && i.IsGift);
            source.Status.Should().Be("cancelled");
            source.ParentOrderId.Should().Be(mainId);
            db.OrderLineages.Count(l => l.OperationId == "SM-MERGE-1").Should().Be(1);
        }

        // 幂等重放：同一 clientRequestId 不产生新单/新血缘
        var again = await _client.SendAsync(Req(HttpMethod.Post, "/api/order/merge", body: request));
        using var doc2 = Doc(again);
        doc2.RootElement.GetProperty("data").EnumerateArray().Single().GetProperty("orderId").GetInt64().Should().Be(mainId);
        using (var scope = _factory.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<OmsDbContext>().OrderLineages
                .Count(l => l.OperationId == "SM-MERGE-1").Should().Be(1);

        var lineageResp = await _client.SendAsync(Req(HttpMethod.Get, $"/api/order/{mainId}/lineage"));
        using var lineageDoc = Doc(lineageResp);
        lineageDoc.RootElement.GetProperty("data")[0].GetProperty("action").GetString().Should().Be("merge");
    }

    [Fact]
    public async Task Split_AllocatesPaidWithRemainder_WritesLineage_AndIsIdempotent()
    {
        var id = CreateOrder("SP", "paid", 100.01m, items: new[]
            { ("SKU-1", 1, 33.33m, false), ("SKU-2", 1, 33.33m, false), ("SKU-3", 1, 33.35m, false), ("GIFT", 1, 0m, true) });
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
            var o = Load(id, db);
            var itemIds = o.Items.Select(i => i.ItemId).ToList();
            var body = new
            {
                groups = new[] { new { itemIds = new[] { itemIds[0], itemIds[3] } }, new { itemIds = new[] { itemIds[1] } }, new { itemIds = new[] { itemIds[2] } } },
                reason = "按仓库拆单", clientRequestId = "SM-SPLIT-1",
            };
            var resp = await _client.SendAsync(Req(HttpMethod.Post, $"/api/order/{id}/split", body: body));
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            using var doc = Doc(resp);
            doc.RootElement.GetProperty("code").GetInt32().Should().Be(200, doc.RootElement.GetProperty("msg").GetString());
            var children = doc.RootElement.GetProperty("data").EnumerateArray().ToList();
            children.Should().HaveCount(3);
            children.Sum(c => c.GetProperty("paidAmount").GetDecimal()).Should().Be(100.01m);
            children.Select(c => c.GetProperty("totalAmount").GetDecimal()).Sum().Should().Be(100.01m);

            var parent = Load(id, db);
            parent.Status.Should().Be("cancelled");
            parent.OrderType.Should().Be("split");
            var childRows = children.Select(c => Load(c.GetProperty("orderId").GetInt64(), db)).ToList();
            childRows.Should().OnlyContain(c => c.ParentOrderId == id && c.OrderType == "split" && c.Status == "paid");
            childRows.Sum(c => c.Items.Where(i => !i.IsGift).Sum(i => i.Amount)).Should().Be(100.01m);
            childRows.SelectMany(c => c.Items).Should().Contain(i => i.ChannelSkuCode == "GIFT" && i.IsGift);
            db.OrderLineages.Count(l => l.OperationId == "SM-SPLIT-1").Should().Be(1);

            // 幂等重放
            var again = await _client.SendAsync(Req(HttpMethod.Post, $"/api/order/{id}/split", body: body));
            using var doc2 = Doc(again);
            doc2.RootElement.GetProperty("data").EnumerateArray().Should().HaveCount(3);
            db.OrderLineages.Count(l => l.OperationId == "SM-SPLIT-1").Should().Be(1);
        }
    }

    [Fact]
    public async Task Merge_Rejects_WmsPushed_And_CrossWarehouse()
    {
        var pushed = CreateOrder("PUSH", "paid", 50m, items: new[] { ("SKU-P", 1, 50m, false) });
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
            db.Orders.First(x => x.OrderId == pushed).WmsOutboundOrderId = 12345;
            db.SaveChanges();
        }
        var other = CreateOrder("OTH", "paid", 50m, warehouse: "WH-BJ-02", items: new[] { ("SKU-P", 1, 50m, false) });
        var ok = CreateOrder("OK", "paid", 50m, items: new[] { ("SKU-P", 1, 50m, false) });

        var r1 = await _client.SendAsync(Req(HttpMethod.Post, "/api/order/merge", body: new { orderIds = new[] { pushed, other } }));
        using var d1 = Doc(r1);
        d1.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        d1.RootElement.GetProperty("msg").GetString().Should().Contain("已下推 WMS");

        var r2 = await _client.SendAsync(Req(HttpMethod.Post, "/api/order/merge", body: new { orderIds = new[] { other, ok } }));
        using var d2 = Doc(r2);
        d2.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        d2.RootElement.GetProperty("msg").GetString().Should().Contain("同一分配仓库");
    }

    [Fact]
    public async Task SplitMerge_Respects_SalesDataScope()
    {
        // 业务员只能操作自己创建的订单，凭 ID 操作他人订单返回 404
        var mine = CreateOrder("SCOPE", "created", 0, createdBy: 3, items: new[] { ("SKU-S", 1, 20m, false), ("SKU-T", 1, 30m, false) });
        var others = CreateOrder("SCOPE2", "created", 0, createdBy: 1, items: new[] { ("SKU-S", 1, 20m, false) });

        var r1 = await _client.SendAsync(Req(HttpMethod.Post, $"/api/order/{others}/split", "editor,yiyi_sales", "3",
            new { groups = new[] { new { itemIds = new long[] { 1 } }, new { itemIds = new long[] { 2 } } } }));
        using var d1 = Doc(r1);
        d1.RootElement.GetProperty("code").GetInt32().Should().Be(404);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
            var itemIds = Load(mine, db).Items.Select(i => i.ItemId).ToList();
            var body = new { groups = new[] { new { itemIds = new[] { itemIds[0] } }, new { itemIds = new[] { itemIds[1] } } } };
            var r2 = await _client.SendAsync(Req(HttpMethod.Post, $"/api/order/{mine}/split", "editor,yiyi_sales", "3", body));
            using var d2 = Doc(r2);
            d2.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        }
    }

    [Fact]
    public async Task MergeCandidates_Returns_SameContextOrders()
    {
        var a = CreateOrder("CAND-A", "created", 0, items: new[] { ("SKU-C", 1, 10m, false) });
        var b = CreateOrder("CAND-B", "created", 0, items: new[] { ("SKU-C", 2, 10m, false) });
        var resp = await _client.SendAsync(Req(HttpMethod.Get, $"/api/order/{a}/merge-candidates"));
        using var doc = Doc(resp);
        var arr = doc.RootElement.GetProperty("data").EnumerateArray().Select(x => x.GetProperty("orderId").GetInt64()).ToList();
        arr.Should().Contain(b);
    }
}
