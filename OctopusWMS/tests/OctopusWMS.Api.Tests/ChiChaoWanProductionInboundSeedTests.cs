using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 易潮玩完工入库（生产入库单）种子：只对已完工（completed）工单生成入库单；
/// 演示当前 3 张 WO-EY 均为已排产待开工（scheduled），因此不会提前入库；
/// 以及销售出库单与订单/计划产量的数量闭环。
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
    public void SeedProductionInbound_DoesNotReceiveBeforeWorkOrdersComplete()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);

        WmsDbSeeder.SeedChiChaoWanProductionInbound(db);

        // 演示当前日期 2026-12-18 三张工单均未完工（scheduled）：不允许提前产生完工入库单
        DemoCompanyProfile.ProductionOrders.Should().OnlyContain(w => w.Status == DemoCompanyProfile.WorkOrderStatusScheduled);
        db.InboundOrders.Where(i => i.InboundType == "production").Should().BeEmpty();
    }

    [Fact]
    public void SeedProductionInbound_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);

        WmsDbSeeder.SeedChiChaoWanProductionInbound(db);
        WmsDbSeeder.SeedChiChaoWanProductionInbound(db);

        var completed = DemoCompanyProfile.ProductionOrders.Count(w => w.Status == "completed");
        db.InboundOrders.Count(i => i.InboundCode.StartsWith("IN-PRD-EY-"))
            .Should().Be(completed);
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
    public void PlannedProduction_CoversPendingOutboundDemand()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);

        WmsDbSeeder.SeedChiChaoWanProductionInbound(db);
        WmsDbSeeder.SeedLiSiOutbound(db);

        // 未完工 → 无完工入库；但计划产量必须覆盖待出库需求（按 SKU 汇总），完工入库后即可发运
        db.InboundOrders.Where(i => i.InboundType == "production").Should().BeEmpty();

        var outboundBySku = db.OutboundOrders.Include(o => o.Items)
            .Where(o => o.OutboundCode.StartsWith("OUT-LS-"))
            .SelectMany(o => o.Items)
            .GroupBy(i => i.PlmProductId ?? 0L)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.RequestedQty));

        outboundBySku.Should().NotBeEmpty();
        foreach (var (productId, demand) in outboundBySku)
        {
            var planned = DemoCompanyProfile.ProductionOrders
                .Where(w => DemoCompanyProfile.ProductIdFor(w.SkuCode) == productId)
                .Sum(w => w.PlannedQty);
            planned.Should().BeGreaterThanOrEqualTo(demand,
                $"产品 {productId} 待出库 {demand}，计划产量仅 {planned}");
        }
    }
}
