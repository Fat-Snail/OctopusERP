using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Tests;

/// <summary>李四两笔成交业务的 OMS 订单种子：跨库回链 CRM 合同 + PLM 产品 + 幂等校验。</summary>
public class LiSiOrdersSeedTests
{
    private static SqliteConnection NewDb(out OmsDbContext db)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<OmsDbContext>().UseSqlite(conn).Options;
        db = new OmsDbContext(options);
        db.Database.EnsureCreated();
        return conn;
    }

    private static void PlantShops(OmsDbContext db)
    {
        var now = DateTime.UtcNow;
        db.Channels.AddRange(
            new OmsChannel { ChannelCode = "ALIBABA", ChannelName = "阿里巴巴 1688", ChannelType = "marketplace", Status = "active", CreatedAt = now },
            new OmsChannel { ChannelCode = "WECHAT_PRIVATE", ChannelName = "企微私域", ChannelType = "private_domain", Status = "active", CreatedAt = now });
        db.SaveChanges();
        var ali = db.Channels.First(c => c.ChannelCode == "ALIBABA");
        var wechat = db.Channels.First(c => c.ChannelCode == "WECHAT_PRIVATE");
        db.Shops.AddRange(
            new OmsShop { ChannelId = ali.ChannelId, ShopCode = "EY-ALI-01", ShopName = "易潮玩阿里店01", Status = "active", CreatedAt = now },
            new OmsShop { ChannelId = wechat.ChannelId, ShopCode = "EY-WECHAT", ShopName = "易潮玩企微私域店", Status = "active", CreatedAt = now });
        db.SaveChanges();
    }

    [Fact]
    public void SeedLiSiOrders_CreatesThreeOrdersWithCrossDbLinks()
    {
        using var conn = NewDb(out var db);
        PlantShops(db);

        OmsDbSeeder.SeedLiSiOrders(db);

        var orders = db.Orders.Include(o => o.Items).ToList();
        orders.Should().HaveCount(DemoCompanyProfile.LiSiOrders.Length);

        var custom = orders.Single(o => o.ExternalOrderNo == "EY-LS-CUSTOM-001");
        custom.OrderId.Should().Be(DemoCompanyProfile.OrderIdFor("EY-LS-CUSTOM-001"));
        custom.Status.Should().Be("paid");
        custom.TotalAmount.Should().Be(34000m);
        custom.PaidAmount.Should().Be(34000m);
        custom.CrmContractId.Should().Be(DemoCompanyProfile.CrmContractIdFor(DemoCompanyProfile.BizDocs.CustomContractCode));
        custom.Items.Should().ContainSingle();
        custom.Items[0].PlmProductId.Should().Be(9001);
        custom.Items[0].Quantity.Should().Be(500);

        foreach (var sub in orders.Where(o => o.ExternalOrderNo.StartsWith("EY-LS-SUB-")))
        {
            sub.CrmContractId.Should().Be(DemoCompanyProfile.CrmContractIdFor(DemoCompanyProfile.BizDocs.SubscriptionContractCode));
            sub.Items.Should().ContainSingle();
            sub.Items[0].PlmProductId.Should().BeGreaterThan(0);
        }
    }

    [Fact]
    public void SeedLiSiOrders_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        PlantShops(db);

        OmsDbSeeder.SeedLiSiOrders(db);
        OmsDbSeeder.SeedLiSiOrders(db);

        db.Orders.Count(o => o.ExternalOrderNo.StartsWith("EY-LS-")).Should().Be(DemoCompanyProfile.LiSiOrders.Length);
        db.Orders.SelectMany(o => o.Items).Count().Should().Be(DemoCompanyProfile.LiSiOrders.Length);
    }

    [Fact]
    public void SeedLiSiOrders_SkipsWhenShopMissing()
    {
        using var conn = NewDb(out var db);
        // 不种店铺：种子应跳过，等下次店铺落地后补种，而不是抛异常或写入脏 ShopId。
        OmsDbSeeder.SeedLiSiOrders(db);
        db.Orders.Should().BeEmpty();
    }
}
