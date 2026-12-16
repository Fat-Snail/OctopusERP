using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 易潮玩完工入库（生产入库单）种子：回链 MES 工单、成品数量口径、幂等校验；
/// 以及销售出库单与订单/工单的数量闭环。
/// </summary>
public class ChiChaoWanProductionInboundSeedTests
{
    private static SqliteConnection NewDb(out WmsDbContext db)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<WmsDbContext>().UseSqlite(conn).Options;
        db = new WmsDbContext(options);
        db.Database.EnsureCreated();
        return conn;
    }

    private static void PlantWarehouse(WmsDbContext db)
    {
        db.Warehouses.Add(new WmsWarehouse
        {
            WarehouseCode = "WH-001", WarehouseName = "华南主仓",
            Status = "active", CreatedAt = DateTime.UtcNow,
        });
        db.SaveChanges();
    }

    [Fact]
    public void SeedProductionInbound_LinksToMesWorkOrders()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);

        WmsDbSeeder.SeedChiChaoWanProductionInbound(db);

        foreach (var wo in DemoCompanyProfile.ProductionOrders)
        {
            var inbound = db.InboundOrders.Include(i => i.Items)
                .Single(i => i.InboundCode == DemoCompanyProfile.ProductionInboundCodeFor(wo.Code));

            inbound.InboundId.Should().Be(DemoCompanyProfile.ProductionInboundIdFor(wo.Code));
            inbound.InboundType.Should().Be("production");
            inbound.Status.Should().Be("completed");
            inbound.MesWorkOrderId.Should().Be(DemoCompanyProfile.WorkOrderIdFor(wo.Code));
            inbound.MesPurchaseOrderId.Should().BeNull(); // 生产入库不挂采购单
            inbound.ReceivedAt.Should().NotBeNull();

            inbound.Items.Should().ContainSingle();
            var item = inbound.Items[0];
            item.PlmProductId.Should().Be(DemoCompanyProfile.ProductIdFor(wo.SkuCode));
            item.ExpectedQty.Should().Be(wo.PlannedQty);
            item.ReceivedQty.Should().Be(wo.CompletedQty);
            item.Unit.Should().Be(DemoCompanyProfile.ProductUnitFor(wo.SkuCode));
        }
    }

    [Fact]
    public void SeedProductionInbound_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);

        WmsDbSeeder.SeedChiChaoWanProductionInbound(db);
        WmsDbSeeder.SeedChiChaoWanProductionInbound(db);

        db.InboundOrders.Count(i => i.InboundCode.StartsWith("IN-PRD-EY-"))
            .Should().Be(DemoCompanyProfile.ProductionOrders.Length);
    }

    [Fact]
    public void SeedProductionInbound_SkipsWhenWarehouseMissing()
    {
        using var conn = NewDb(out var db);
        WmsDbSeeder.SeedChiChaoWanProductionInbound(db);
        db.InboundOrders.Should().BeEmpty();
    }

    [Fact]
    public void SalesOutbounds_CoverAllConfirmedOrders()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);

        WmsDbSeeder.SeedLiSiOutbound(db);

        // 每张已成交 OMS 订单都有一张出库单
        foreach (var order in DemoCompanyProfile.LiSiOrders)
        {
            var outbound = db.OutboundOrders.Include(o => o.Items)
                .Single(o => o.PlatformOrderNo == order.ExternalOrderNo);

            outbound.OutboundType.Should().Be("sales");
            outbound.Status.Should().Be("pending");
            outbound.ShippedAt.Should().BeNull();
            outbound.OmsOrderId.Should().Be(DemoCompanyProfile.OrderIdFor(order.ExternalOrderNo));
            outbound.Items.Should().ContainSingle();
            outbound.Items[0].SkuCode.Should().Be(order.SkuCode);
            outbound.Items[0].RequestedQty.Should().Be(order.Quantity);
        }
    }

    [Fact]
    public void FinishedGoodsStock_CoversPendingOutboundDemand()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);

        WmsDbSeeder.SeedChiChaoWanProductionInbound(db);
        WmsDbSeeder.SeedLiSiOutbound(db);

        // 完工入库量必须覆盖待出库需求量（按 SKU 汇总）
        var inboundBySku = db.InboundOrders.Include(i => i.Items)
            .Where(i => i.InboundType == "production")
            .SelectMany(i => i.Items)
            .GroupBy(i => i.PlmProductId ?? 0L)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.ReceivedQty));

        var outboundBySku = db.OutboundOrders.Include(o => o.Items)
            .Where(o => o.OutboundCode.StartsWith("OUT-LS-"))
            .SelectMany(o => o.Items)
            .GroupBy(i => i.PlmProductId ?? 0L)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.RequestedQty));

        outboundBySku.Should().NotBeEmpty();
        foreach (var (productId, demand) in outboundBySku)
        {
            inboundBySku.Should().ContainKey(productId);
            inboundBySku[productId].Should().BeGreaterThanOrEqualTo(demand,
                $"产品 {productId} 待出库 {demand}，完工入库仅 {inboundBySku.GetValueOrDefault(productId)}");
        }
    }
}
