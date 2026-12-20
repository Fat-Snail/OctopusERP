using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusCRM.Api.Persistence;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Tests;

/// <summary>易潮玩下游经销体系种子（docs/requirements/DEMO_COMPANY_PROFILE.md 契约）落地 + 幂等校验。</summary>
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
        foreach (var (code, name, type, level, source, model) in DemoCompanyProfile.Customers)
        {
            var c = db.Customers.Single(x => x.CustomerCode == code);
            c.CustomerName.Should().Be(name);
            c.CustomerType.Should().Be(type);
            c.Level.Should().Be(level);
            c.SourceChannel.Should().Be(source);
            c.BusinessModel.Should().Be(model);
            DemoCompanyProfile.CustomerTypes.IsValid(c.CustomerType!).Should().BeTrue();
            DemoCompanyProfile.LeadSources.IsValid(c.SourceChannel!).Should().BeTrue();
            DemoCompanyProfile.CustomerBusinessModels.IsValid(c.BusinessModel!).Should().BeTrue();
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

    [Fact]
    public void SeedCompanyProfileLeads_PlantsAllContractLeadsWithSource()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.SeedCompanyProfileLeads(db);

        db.Leads.Count(l => l.LeadCode.StartsWith("LED-EY-")).Should().Be(DemoCompanyProfile.Leads.Length);
        foreach (var (code, name, source, model, stage, intent, contact, phone) in DemoCompanyProfile.Leads)
        {
            var lead = db.Leads.Single(x => x.LeadCode == code);
            lead.LeadName.Should().Be(name);
            lead.SourceChannel.Should().Be(source);
            lead.BusinessModel.Should().Be(model);
            lead.Stage.Should().Be(stage);
            lead.ConvertedCustomerId.Should().BeNull();
            DemoCompanyProfile.LeadSources.IsValid(lead.SourceChannel!).Should().BeTrue();
            DemoCompanyProfile.LeadStages.IsValid(lead.Stage).Should().BeTrue();
        }
        // 百度/抖音为潜客主要来源
        db.Leads.Count(l => l.SourceChannel == DemoCompanyProfile.LeadSources.Baidu
            || l.SourceChannel == DemoCompanyProfile.LeadSources.Douyin).Should().BeGreaterThanOrEqualTo(4);
    }

    [Fact]
    public void SeedCompanyProfileLeads_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.SeedCompanyProfileLeads(db);
        CrmDbSeeder.SeedCompanyProfileLeads(db);
        db.Leads.Count(l => l.LeadCode.StartsWith("LED-EY-")).Should().Be(DemoCompanyProfile.Leads.Length);
    }

    [Fact]
    public async Task ConvertLead_CreatesCustomerAndIsIdempotent()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.SeedCompanyProfileLeads(db);
        var svc = new LeadService(db);

        // 转化一条"加盟"潜客 → 应生成加盟商类型客户，来源/模式带入
        var franchiseLead = db.Leads.Single(l => l.LeadCode == "LED-EY-001");
        var (customer, error) = await svc.ConvertAsync(franchiseLead.LeadId, 1, "B");
        error.Should().BeNull();
        customer!.CustomerType.Should().Be(DemoCompanyProfile.CustomerTypes.Franchisee);
        customer.SourceChannel.Should().Be(DemoCompanyProfile.LeadSources.Baidu);
        customer.BusinessModel.Should().Be(DemoCompanyProfile.CustomerBusinessModels.Franchise);
        customer.Status.Should().Be("active");

        db.Leads.Single(l => l.LeadId == franchiseLead.LeadId).ConvertedCustomerId.Should().Be(customer.CustomerId);
        db.Leads.Single(l => l.LeadId == franchiseLead.LeadId).Stage.Should().Be(DemoCompanyProfile.LeadStages.Converted);

        // 再次转化：不重复建客户
        var customersBefore = db.Customers.Count();
        var (again, againError) = await svc.ConvertAsync(franchiseLead.LeadId, 1, "B");
        againError.Should().BeNull();
        again!.CustomerId.Should().Be(customer.CustomerId);
        db.Customers.Count().Should().Be(customersBefore);
    }
}
