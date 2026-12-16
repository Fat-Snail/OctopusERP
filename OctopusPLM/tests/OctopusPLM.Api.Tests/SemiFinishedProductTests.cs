using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusPLM.Api.Services;
using OctopusPLM.Infrastructure.Persistence;

namespace OctopusPLM.Api.Tests;

/// <summary>
/// 成品/半成品统一产品模型（主流 ItemType 口径）回归：
/// - 成品 ItemType=finished（9001-9003）；
/// - 半成品白胚提升为 plm_product（9101+，SkuCode=MaterialCode 关联物料表）；
/// - 幂等 + 存量库 ItemType 回填；
/// - 产品列表按 itemType 筛选。
/// </summary>
public class SemiFinishedProductTests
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
    public void FinishedProducts_GetItemTypeFinished()
    {
        using var conn = NewDb(out var db);
        PlmDbSeeder.SeedChiChaoWanProducts(db);

        foreach (var p in DemoCompanyProfile.Products)
        {
            var sku = db.ProductSkus.Single(s => s.SkuCode == p.SkuCode);
            var product = db.Products.Single(x => x.ProductId == sku.ProductId);
            product.ItemType.Should().Be(DemoCompanyProfile.ItemTypes.Finished);
        }
    }

    [Fact]
    public void SeedSemiFinishedProducts_PlantsProductsWithFixedIdAndMaterialSkuLink()
    {
        using var conn = NewDb(out var db);
        PlmDbSeeder.SeedChiChaoWanProducts(db);
        PlmDbSeeder.SeedSemiFinishedProducts(db);

        foreach (var s in DemoCompanyProfile.SemiFinishedProducts)
        {
            var sku = db.ProductSkus.Single(x => x.SkuCode == s.SkuCode);
            sku.ProductId.Should().Be(DemoCompanyProfile.SemiFinishedProductIdFor(s.SkuCode),
                $"{s.SkuCode} 必须使用契约固定 ID 9101+");
            sku.CostPrice.Should().Be(s.CostPrice);
            sku.Price.Should().Be(0, "半成品不直接对外销售");

            var product = db.Products.Single(x => x.ProductId == sku.ProductId);
            product.ItemType.Should().Be(DemoCompanyProfile.ItemTypes.SemiFinished);
            product.ProductName.Should().Be(s.ProductName);

            // SkuCode = MaterialCode：与物料表一一关联，采购/BOM 仍引用物料
            DemoCompanyProfile.Materials.Any(m => m.Code == s.SkuCode).Should().BeTrue();
        }
    }

    [Fact]
    public void SeedSemiFinishedProducts_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        PlmDbSeeder.SeedChiChaoWanProducts(db);
        PlmDbSeeder.SeedSemiFinishedProducts(db);
        PlmDbSeeder.SeedSemiFinishedProducts(db);

        var codes = DemoCompanyProfile.SemiFinishedProducts.Select(p => p.SkuCode).ToHashSet();
        db.ProductSkus.Count(s => codes.Contains(s.SkuCode)).Should().Be(codes.Count);
    }

    [Fact]
    public void IdSegments_DoNotOverlap()
    {
        using var conn = NewDb(out var db);
        PlmDbSeeder.SeedChiChaoWanProducts(db);
        PlmDbSeeder.SeedSemiFinishedProducts(db);

        var finishedIds = DemoCompanyProfile.Products.Select(p => DemoCompanyProfile.ProductIdFor(p.SkuCode)).ToHashSet();
        var semiIds = DemoCompanyProfile.SemiFinishedProducts
            .Select(s => DemoCompanyProfile.SemiFinishedProductIdFor(s.SkuCode)).ToHashSet();
        finishedIds.Intersect(semiIds).Should().BeEmpty("成品 9001+ 与半成品 9101+ ID 段不得重叠");
        db.Products.Count(p => semiIds.Contains(p.ProductId)).Should().Be(semiIds.Count);
    }

    [Fact]
    public async Task ProductList_CanFilterByItemType()
    {
        using var conn = NewDb(out var db);
        PlmDbSeeder.SeedChiChaoWanProducts(db);
        PlmDbSeeder.SeedSemiFinishedProducts(db);
        var svc = new ProductService(db);

        var (finished, _) = await svc.GetListAsync(1, 100, null, null, null, itemType: DemoCompanyProfile.ItemTypes.Finished);
        finished.Should().OnlyContain(r => r.ItemType == DemoCompanyProfile.ItemTypes.Finished);
        finished.Should().HaveCount(DemoCompanyProfile.Products.Length);

        var (semi, _) = await svc.GetListAsync(1, 100, null, null, null, itemType: DemoCompanyProfile.ItemTypes.SemiFinished);
        semi.Should().OnlyContain(r => r.ItemType == DemoCompanyProfile.ItemTypes.SemiFinished);
        semi.Should().HaveCount(DemoCompanyProfile.SemiFinishedProducts.Length);
    }

    [Fact]
    public void SeedSemiFinishedProducts_BackfillsLegacyFinishedItemType()
    {
        using var conn = NewDb(out var db);
        PlmDbSeeder.SeedChiChaoWanProducts(db);

        // 模拟存量库：把成品 ItemType 清空（旧库加列后默认值）
        foreach (var p in db.Products.Where(p => p.ProductId >= 9001 && p.ProductId <= 9003))
            p.ItemType = "";
        db.SaveChanges();

        PlmDbSeeder.SeedSemiFinishedProducts(db);

        db.Products.Where(p => p.ProductId >= 9001 && p.ProductId <= 9003)
            .Should().OnlyContain(p => p.ItemType == DemoCompanyProfile.ItemTypes.Finished);
    }
}
