using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Tests;

/// <summary>易潮玩电商渠道与店铺种子（docs/requirements/DEMO_COMPANY_PROFILE.md 契约）落地 + 幂等校验。</summary>
public class CompanyProfileSeedTests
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

    [Fact]
    public void SeedCompanyProfileShops_PlantsContractChannelsAndShops()
    {
        using var conn = NewDb(out var db);
        OmsDbSeeder.Seed(db); // 完整种子：先建基准渠道(DOUYIN/AMAZON/SHOPIFY)，再补易潮玩渠道店铺

        foreach (var (code, name, type) in DemoCompanyProfile.Channels)
        {
            var c = db.Channels.Single(x => x.ChannelCode == code);
            c.ChannelName.Should().Be(name);
            c.ChannelType.Should().Be(type);
        }
        // 百度百家号为内容推广渠道
        db.Channels.Single(x => x.ChannelCode == "BAIDU").ChannelType.Should().Be(DemoCompanyProfile.ChannelTypePromotion);
        // 企微私域为私域渠道
        db.Channels.Single(x => x.ChannelCode == "WECHAT_PRIVATE").ChannelType.Should().Be("private_domain");

        foreach (var (shopCode, channelCode, shopName, region, currency) in DemoCompanyProfile.Shops)
        {
            var s = db.Shops.Single(x => x.ShopCode == shopCode);
            s.ShopName.Should().Be(shopName);
            s.Region.Should().Be(region);
            s.Currency.Should().Be(currency);
            s.Channel!.ChannelCode.Should().Be(channelCode);
        }
        db.Shops.Count(s => s.ShopCode.StartsWith("EY-ALI-")).Should().Be(5, "阿里巴巴 5 家潮玩店");
    }

    [Fact]
    public void SeedCompanyProfileShops_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        OmsDbSeeder.Seed(db);
        var shopsBefore = db.Shops.Count(s => s.ShopCode.StartsWith("EY-"));
        OmsDbSeeder.SeedCompanyProfileShops(db);
        db.Shops.Count(s => s.ShopCode.StartsWith("EY-")).Should().Be(shopsBefore);
    }
}
