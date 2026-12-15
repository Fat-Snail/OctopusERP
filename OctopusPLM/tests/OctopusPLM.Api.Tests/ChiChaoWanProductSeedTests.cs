using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusPLM.Infrastructure.Persistence;

namespace OctopusPLM.Api.Tests;

/// <summary>易潮玩三款产品 SKU 种子：固定 ProductId（跨库关联）+ 幂等校验。</summary>
public class ChiChaoWanProductSeedTests
{
    private static SqliteConnection NewDb(out PlmDbContext db)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<PlmDbContext>().UseSqlite(conn).Options;
        db = new PlmDbContext(options);
        db.Database.EnsureCreated();
        return conn;
    }

    [Fact]
    public void SeedChiChaoWanProducts_PlantsSkuWithFixedId()
    {
        using var conn = NewDb(out var db);
        PlmDbSeeder.SeedChiChaoWanProducts(db);

        foreach (var p in DemoCompanyProfile.Products)
        {
            var sku = db.ProductSkus.Single(s => s.SkuCode == p.SkuCode);
            sku.Price.Should().Be(p.Price);
            sku.ProductId.Should().Be(DemoCompanyProfile.ProductIdFor(p.SkuCode),
                $"{p.SkuCode} 必须使用契约固定 ID 供 CRM 跨库引用");
            var product = db.Products.Single(x => x.ProductId == sku.ProductId);
            product.ProductName.Should().Be(p.ProductName);
            product.Status.Should().Be("active");
        }

        db.Categories.Any(c => c.Name == DemoCompanyProfile.ProductCategoryName).Should().BeTrue();
    }

    [Fact]
    public void SeedChiChaoWanProducts_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        PlmDbSeeder.SeedChiChaoWanProducts(db);
        PlmDbSeeder.SeedChiChaoWanProducts(db);

        db.ProductSkus.Count(s => DemoCompanyProfile.Products.Select(p => p.SkuCode).Contains(s.SkuCode))
            .Should().Be(DemoCompanyProfile.Products.Length);
        db.Products.Count(p => p.ProductId >= 9001 && p.ProductId <= 9003).Should().Be(3);
    }
}
