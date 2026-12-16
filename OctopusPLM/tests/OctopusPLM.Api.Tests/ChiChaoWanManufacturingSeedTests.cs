using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusPLM.Core.Entities;
using OctopusPLM.Infrastructure.Persistence;

namespace OctopusPLM.Api.Tests;

/// <summary>易潮玩 BOM 种子：物料主数据 + 已发布制造版本(BOM/工序) + 幂等校验。</summary>
public class ChiChaoWanManufacturingSeedTests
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

    private static void PlantProducts(PlmDbContext db) => PlmDbSeeder.SeedChiChaoWanProducts(db);

    [Fact]
    public void SeedMaterials_And_ReleasedVersions_WithBomAndOperations()
    {
        using var conn = NewDb(out var db);
        PlantProducts(db);
        PlmDbSeeder.SeedChiChaoWanManufacturing(db);

        foreach (var (code, name, category, unit, _, _) in DemoCompanyProfile.Materials)
        {
            var mat = db.Materials.Single(m => m.MaterialCode == code);
            mat.MaterialName.Should().Be(name);
            mat.MaterialType.Should().Be(category);
            mat.BaseUnit.Should().Be(unit);
            mat.MaterialId.Should().Be(DemoCompanyProfile.MaterialIdFor(code));
        }

        foreach (var mfg in DemoCompanyProfile.Manufacturing)
        {
            var productId = DemoCompanyProfile.ProductIdFor(mfg.SkuCode);
            var version = db.ManufacturingVersions.Single(v => v.ProductId == productId && v.Version == mfg.Version);
            version.Status.Should().Be("released");
            version.BomItems.Should().HaveCount(mfg.Lines.Length);
            version.Operations.Should().HaveCount(mfg.Operations.Length);
            foreach (var line in mfg.Lines)
            {
                var item = version.BomItems.Single(b => b.MaterialCode == line.MaterialCode);
                item.Quantity.Should().Be(line.Quantity);
                item.MaterialId.Should().Be(DemoCompanyProfile.MaterialIdFor(line.MaterialCode));
            }
        }
    }

    [Fact]
    public void SeedChiChaoWanManufacturing_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        PlantProducts(db);
        PlmDbSeeder.SeedChiChaoWanManufacturing(db);
        PlmDbSeeder.SeedChiChaoWanManufacturing(db);

        db.Materials.Count().Should().Be(DemoCompanyProfile.Materials.Length);
        db.ManufacturingVersions.Count().Should().Be(DemoCompanyProfile.Manufacturing.Length);
        db.ManufacturingBomItems.Count()
            .Should().Be(DemoCompanyProfile.Manufacturing.Sum(m => m.Lines.Length));
        db.Set<ManufacturingOperation>().Count()
            .Should().Be(DemoCompanyProfile.Manufacturing.Sum(m => m.Operations.Length));
    }
}
