using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-29 退货授权 RMA：创建/预约/退货入库（return 库存，非可售）/幂等/原单关联校验。</summary>
public class RmaTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public RmaTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<(int Code, JsonElement Data)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"));
    }

    private WmsDbContext NewDb() => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<WmsDbContext>();

    [Fact]
    public async Task Seed_HasLinkedRmas()
    {
        using var db = NewDb();
        var rmas = db.Rmas.ToList();
        rmas.Should().HaveCountGreaterThanOrEqualTo(2);
        rmas.Should().Contain(x => x.AfterSaleNo != null && x.Status == "received" && x.InboundCode != null);
    }

    [Fact]
    public async Task Create_WithFakeOutbound_IsRejected()
    {
        using var db = NewDb();
        var wh = db.Warehouses.First();
        var (code, _) = await Read(await _client.PostAsJsonAsync("/api/rma", new
        {
            warehouseId = wh.WarehouseId, productName = "纯棉圆领 T 恤", quantity = 1,
            originalOutboundCode = "OUT-NOT-EXIST", reason = "测试",
        }));
        code.Should().Be(400);
    }

    [Fact]
    public async Task Create_Appoint_Receive_IsIdempotent_AndUsesReturnStock()
    {
        using (var db = NewDb())
        {
            // 锚定端到端链路 A 的海外仓（避免 First(overseas) 选中无演示库存的仓导致偶发失败）
            var wh = db.Warehouses.First(x => x.WarehouseCode == OctopusCommon.Seeding.DemoScenarioCatalog.WarehouseCode(OctopusCommon.Seeding.DemoScenarioCatalog.Completed));
            var (code, data) = await Read(await _client.PostAsJsonAsync("/api/rma", new
            {
                warehouseId = wh.WarehouseId, plmProductId = 4L, skuCode = "TS-RED-M",
                productName = "纯棉圆领 T 恤", quantity = 3, reason = "退货测试",
            }));
            code.Should().Be(200);
            data.GetProperty("rmaNo").GetString().Should().StartWith("RMA-");
        }

        using (var db = NewDb())
        {
            var rma = db.Rmas.OrderByDescending(x => x.RmaId).First();
            var (c1, _) = await Read(await _client.PostAsJsonAsync($"/api/rma/{rma.RmaId}/appoint",
                new { at = DateTime.UtcNow.AddDays(1), carrier = "DHL", trackingNo = "TRK-RMA-TEST" }));
            c1.Should().Be(200);
            var (c2, _) = await Read(await _client.PostAsJsonAsync($"/api/rma/{rma.RmaId}/receive", new { receivedQty = 3 }));
            c2.Should().Be(200);
            var (c3, _) = await Read(await _client.PostAsJsonAsync($"/api/rma/{rma.RmaId}/receive", new { receivedQty = 3 }));
            c3.Should().Be(200, "重复收货应幂等");
        }

        using (var db = NewDb())
        {
            var rma = db.Rmas.OrderByDescending(x => x.RmaId).First();
            rma.Status.Should().Be("received");
            rma.InboundCode.Should().NotBeNullOrEmpty();
            var inbound = db.InboundOrders.First(x => x.InboundCode == rma.InboundCode);
            inbound.InboundType.Should().Be("return");
            inbound.StockType.Should().Be("return");
            db.Inventories.Any(x => x.WarehouseId == rma.WarehouseId
                && x.ProductCode == "TS-RED-M" && x.StockStatus == "return").Should().BeTrue();
        }
    }
}
