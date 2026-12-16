using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Tests;

/// <summary>李四郭志业定制单的销售出库种子：回链 OMS 订单 + CRM 合同 + 幂等校验。</summary>
public class LiSiOutboundSeedTests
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
    public void SeedLiSiOutbound_LinksToOmsOrderAndCrmContract()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);

        WmsDbSeeder.SeedLiSiOutbound(db);

        var outbound = db.OutboundOrders.Include(o => o.Items)
            .Single(o => o.OutboundCode == DemoCompanyProfile.LiSiOutboundCode);

        outbound.OutboundId.Should().Be(DemoCompanyProfile.LiSiOutboundId);
        outbound.OutboundType.Should().Be("sales");
        outbound.Status.Should().Be("pending");
        outbound.ShippedAt.Should().BeNull(); // 计划 2027-01-21 出库，尚未发货
        outbound.OmsOrderId.Should().Be(DemoCompanyProfile.OrderIdFor("EY-LS-CUSTOM-001"));
        outbound.CrmContractId.Should().Be(
            DemoCompanyProfile.CrmContractIdFor(DemoCompanyProfile.BizDocs.CustomContractCode));
        outbound.Items.Should().ContainSingle();
        outbound.Items[0].SkuCode.Should().Be("MC-FRXX-LM-054-A");
        outbound.Items[0].PlmProductId.Should().Be(9001);
        outbound.Items[0].RequestedQty.Should().Be(500);
        outbound.Items[0].ShippedQty.Should().Be(0);
    }

    [Fact]
    public void SeedLiSiOutbound_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);

        WmsDbSeeder.SeedLiSiOutbound(db);
        WmsDbSeeder.SeedLiSiOutbound(db);

        db.OutboundOrders.Count(o => o.OutboundCode == DemoCompanyProfile.LiSiOutboundCode).Should().Be(1);
    }

    [Fact]
    public void SeedLiSiOutbound_SkipsWhenWarehouseMissing()
    {
        using var conn = NewDb(out var db);
        WmsDbSeeder.SeedLiSiOutbound(db);
        db.OutboundOrders.Should().BeEmpty();
    }
}
