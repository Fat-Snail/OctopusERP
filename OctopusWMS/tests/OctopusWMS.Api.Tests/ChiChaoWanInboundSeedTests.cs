using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Tests;

/// <summary>易潮玩采购入库种子：IN-EY-* 回链 MES 采购单固定 ID + 幂等校验。</summary>
public class ChiChaoWanInboundSeedTests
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
            WarehouseCode = "WH-003", WarehouseName = "原材料仓",
            Status = "active", CreatedAt = DateTime.UtcNow,
        });
        db.SaveChanges();
    }

    [Fact]
    public void SeedInbound_LinksBackToMesPurchaseOrders()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);
        WmsDbSeeder.SeedChiChaoWanInbound(db);

        foreach (var po in DemoCompanyProfile.Purchases.Where(p => p.Status == "approved"))
        {
            var inboundCode = DemoCompanyProfile.InboundCodeFor(po.Code);
            var inbound = db.InboundOrders.Single(i => i.InboundCode == inboundCode);
            inbound.InboundId.Should().Be(DemoCompanyProfile.InboundIdFor(po.Code));
            inbound.InboundType.Should().Be("purchase");
            inbound.MesPurchaseOrderId.Should().Be(DemoCompanyProfile.PurchaseIdFor(po.Code));
            inbound.Status.Should().Be("completed");
            inbound.Items.Should().HaveCount(po.Lines.Length);
            inbound.Items.Sum(i => i.ReceivedQty).Should().Be(po.Lines.Sum(l => l.Quantity));
        }
    }

    [Fact]
    public void SeedChiChaoWanInbound_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);
        WmsDbSeeder.SeedChiChaoWanInbound(db);
        WmsDbSeeder.SeedChiChaoWanInbound(db);

        db.InboundOrders.Count(i => i.InboundCode.StartsWith("IN-EY-"))
            .Should().Be(DemoCompanyProfile.Purchases.Length);
    }
}
