using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusCRM.Api.Persistence;

namespace OctopusCRM.Api.Tests;

/// <summary>易潮玩下游经销体系种子（DEMO_COMPANY_PROFILE.md 契约）落地 + 幂等校验。</summary>
public class CompanyProfileSeedTests
{
    private static SqliteConnection NewDb(out CrmDbContext db)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(conn).Options;
        db = new CrmDbContext(options);
        db.Database.EnsureCreated();
        return conn;
    }

    [Fact]
    public void SeedCompanyProfileCustomers_PlantsAllContractCustomersWithType()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.SeedCompanyProfileCustomers(db);

        db.Customers.Count(c => c.CustomerCode.StartsWith("CUS-EY-")).Should().Be(DemoCompanyProfile.Customers.Length);
        foreach (var (code, name, type, level) in DemoCompanyProfile.Customers)
        {
            var c = db.Customers.Single(x => x.CustomerCode == code);
            c.CustomerName.Should().Be(name);
            c.CustomerType.Should().Be(type);
            c.Level.Should().Be(level);
            DemoCompanyProfile.CustomerTypes.IsValid(c.CustomerType!).Should().BeTrue();
        }
    }

    [Fact]
    public void SeedCompanyProfileCustomers_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.SeedCompanyProfileCustomers(db);
        CrmDbSeeder.SeedCompanyProfileCustomers(db);
        db.Customers.Count(c => c.CustomerCode.StartsWith("CUS-EY-")).Should().Be(DemoCompanyProfile.Customers.Length);
    }
}
