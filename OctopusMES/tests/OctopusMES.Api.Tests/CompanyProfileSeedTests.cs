using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Tests;

/// <summary>易潮玩上游供应商种子（docs/requirements/DEMO_COMPANY_PROFILE.md 契约）落地 + 幂等校验。</summary>
public class CompanyProfileSeedTests
{
    private static SqliteConnection NewDb(out MesDbContext db)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<MesDbContext>().UseSqlite(conn).Options;
        db = new MesDbContext(options);
        db.Database.EnsureCreated();
        return conn;
    }

    [Fact]
    public void SeedCompanyProfileSuppliers_PlantsAllContractSuppliersWithCategory()
    {
        using var conn = NewDb(out var db);
        MesDbSeeder.SeedCompanyProfileSuppliers(db);

        db.Suppliers.Count(s => s.SupplierCode.StartsWith("SUP-EY-")).Should().Be(DemoCompanyProfile.Suppliers.Length);
        foreach (var (code, name, category) in DemoCompanyProfile.Suppliers)
        {
            var s = db.Suppliers.Single(x => x.SupplierCode == code);
            s.SupplierName.Should().Be(name);
            s.Category.Should().Be(category);
            DemoCompanyProfile.SupplierCategories.IsValid(s.Category).Should().BeTrue();
        }
    }

    [Fact]
    public void SeedCompanyProfileSuppliers_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        MesDbSeeder.SeedCompanyProfileSuppliers(db);
        MesDbSeeder.SeedCompanyProfileSuppliers(db);
        db.Suppliers.Count(s => s.SupplierCode.StartsWith("SUP-EY-")).Should().Be(DemoCompanyProfile.Suppliers.Length);
    }

    [Fact]
    public void CategoryColumn_SelfHealsOnLegacyTable()
    {
        using var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE mes_supplier (SupplierId INTEGER PRIMARY KEY AUTOINCREMENT, SupplierCode TEXT NOT NULL);";
            cmd.ExecuteNonQuery();
        }
        var options = new DbContextOptionsBuilder<MesDbContext>().UseSqlite(conn).Options;
        using var db = new MesDbContext(options);
        MesDbSeeder.EnsureCompatibleSchema(db);
        using var verify = conn.CreateCommand();
        verify.CommandText = "SELECT COUNT(*) FROM pragma_table_info('mes_supplier') WHERE name='Category'";
        Convert.ToInt32(verify.ExecuteScalar()).Should().Be(1);
    }
}
