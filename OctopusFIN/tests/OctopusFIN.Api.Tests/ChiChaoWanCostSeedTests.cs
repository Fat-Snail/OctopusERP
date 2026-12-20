using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusFIN.Api.Persistence;
using D = OctopusCommon.Seeding.DemoCompanyProfile.FinanceDocs;

namespace OctopusFIN.Api.Tests;

/// <summary>
/// 成本核算（产品标准成本卷积）、业务维度回填、COGS 结转与 FIN 角色镜像的种子校验。
/// 口径唯一来自契约 ProductStandardCost()，测试锁定数值防止口径漂移。
/// </summary>
public class ChiChaoWanCostSeedTests
{
    private static FinDbContext NewDb()
    {
        var conn = new SqliteConnection($"Data Source=fin_cost_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        var opt = new DbContextOptionsBuilder<FinDbContext>().UseSqlite(conn).Options;
        var db = new FinDbContext(opt);
        db.Database.EnsureCreated();
        FinDbSeeder.Seed(db);
        return db;
    }

    [Fact]
    public void ProductStandardCost_MatchesContractRollup()
    {
        using var db = NewDb();

        foreach (var (sku, name, _, _, _) in DemoCompanyProfile.Products)
        {
            var obj = db.CostObjects.Single(o => o.ObjectCode == sku);
            obj.ObjectName.Should().Be(name);

            var cost = db.ProductCosts.Single(c => c.ObjectId == obj.ObjectId && c.Version == DemoCompanyProfile.CostVersion);
            var (material, labor, overhead, total) = DemoCompanyProfile.ProductStandardCost(sku);

            cost.MaterialCost.Should().Be(material);
            cost.LaborCost.Should().Be(labor);
            cost.OverheadCost.Should().Be(overhead);
            cost.TotalCost.Should().Be(total);
            // 合计 = 三项之和
            cost.TotalCost.Should().Be(cost.MaterialCost + cost.LaborCost + cost.OverheadCost);
        }

        // 锁定三款卷积结果（docs/plans/FIN_SYSTEM_PLAN.md 5.3 节）
        DemoCompanyProfile.ProductStandardCost("MC-FRXX-LM-054-A").Total.Should().Be(14.25m);
        DemoCompanyProfile.ProductStandardCost("TQ-ETWJ-QC-044-1").Total.Should().Be(21.28m);
        DemoCompanyProfile.ProductStandardCost("TQ-ETWJ-WO-014-1").Total.Should().Be(19.92m);
    }

    [Fact]
    public void CostComponents_AreTraceableToBomAndOperations()
    {
        using var db = NewDb();

        var obj = db.CostObjects.Single(o => o.ObjectCode == "MC-FRXX-LM-054-A");
        var cost = db.ProductCosts.Single(c => c.ObjectId == obj.ObjectId);
        var comps = db.CostComponents.Where(c => c.CostId == cost.CostId).ToList();

        // 3 条 BOM 物料 + 4 道工序 + 1 条制造费用分摊
        comps.Count(c => c.CostElement == "material").Should().Be(3);
        comps.Count(c => c.CostElement == "labor").Should().Be(4);
        comps.Count(c => c.CostElement == "overhead").Should().Be(1);

        // 材料明细金额合计 = 直接材料成本
        comps.Where(c => c.CostElement == "material").Sum(c => c.Amount)
            .Should().BeApproximately(cost.MaterialCost, 0.02m);
        // 物料编码可追溯到契约 BOM
        comps.Where(c => c.CostElement == "material").Select(c => c.RefCode)
            .Should().Contain(["MAT-EY-001", "MAT-EY-002", "MAT-EY-003"]);
        // 工序编码可追溯到契约工序路线
        comps.Where(c => c.CostElement == "labor").Select(c => c.RefCode)
            .Should().Contain("OP-EY-MOLD");
    }

    [Fact]
    public void DimensionBackfill_FillsBusinessDimensionsOnSalesVouchers()
    {
        using var db = NewDb();

        var guoVoucher = db.Vouchers.Single(v => v.SourceRef == D.GuoArInvoice);
        var guoEntries = db.VoucherEntries.Where(e => e.VoucherId == guoVoucher.VoucherId).ToList();
        guoEntries.Should().NotBeEmpty();
        foreach (var e in guoEntries)
        {
            e.CustomerId.Should().Be(DemoCompanyProfile.CrmCustomerIdFor("CUS-LS-001"));
            e.SalesRepId.Should().Be(DemoCompanyProfile.SalesRepLiSiUserId);
            e.ProductId.Should().Be(DemoCompanyProfile.ProductIdFor("MC-FRXX-LM-054-A"));
            e.ChannelId.Should().Be(DemoCompanyProfile.OmsChannelIdFor("ALIBABA"));
            e.ContractId.Should().Be(DemoCompanyProfile.CrmContractIdFor(DemoCompanyProfile.BizDocs.CustomContractCode));
        }

        // 李百诚一张应收含两款产品：已过账分录不拆分，产品维度留空（BI 归为混合订单）
        var liVoucher = db.Vouchers.Single(v => v.SourceRef == D.LiArInvoice);
        var liEntry = db.VoucherEntries.First(e => e.VoucherId == liVoucher.VoucherId);
        liEntry.CustomerId.Should().Be(DemoCompanyProfile.CrmCustomerIdFor("CUS-LS-003"));
        liEntry.SalesRepId.Should().Be(DemoCompanyProfile.SalesRepLiSiUserId);
        liEntry.ChannelId.Should().Be(DemoCompanyProfile.OmsChannelIdFor("WECHAT_PRIVATE"));
        liEntry.ProductId.Should().BeNull();
    }

    [Fact]
    public void CogsVouchers_AreBalancedAndCarryProductDimension()
    {
        using var db = NewDb();

        var guo = db.Vouchers.Single(v => v.SourceRef == "COGS-LS-001");
        guo.TotalDebit.Should().Be(guo.TotalCredit);
        guo.TotalDebit.Should().Be(DemoCompanyProfile.CogsFor("MC-FRXX-LM-054-A", 500m)); // 7125
        guo.Status.Should().Be("posted");

        // 李百诚两款各 100 只：按订单拆两条借 + 两条贷，产品维度精确
        var li = db.Vouchers.Single(v => v.SourceRef == "COGS-LS-003");
        li.TotalDebit.Should().Be(li.TotalCredit);
        var liEntries = db.VoucherEntries.Where(e => e.VoucherId == li.VoucherId).ToList();
        liEntries.Count(e => e.DebitAmount > 0).Should().Be(2);
        liEntries.Count(e => e.CreditAmount > 0).Should().Be(2);
        liEntries.Select(e => e.ProductId).Distinct().Should().BeEquivalentTo(
            [DemoCompanyProfile.ProductIdFor("TQ-ETWJ-QC-044-1"), DemoCompanyProfile.ProductIdFor("TQ-ETWJ-WO-014-1")]);
        // 借方分录为 6401 主营业务成本
        liEntries.Where(e => e.DebitAmount > 0).Should().OnlyContain(e => e.AccountCode == "6401");
        liEntries.Where(e => e.CreditAmount > 0).Should().OnlyContain(e => e.AccountCode == "1405");
    }

    [Fact]
    public void FinUserRoles_AreMirroredFromContract()
    {
        using var db = NewDb();

        db.UserRoles.Should().HaveCount(DemoCompanyProfile.FinUserRoles.Length);
        db.UserRoles.Single(r => r.UmcUserId == DemoCompanyProfile.SalesRepLiSiUserId)
            .FinRole.Should().Be(DemoCompanyProfile.FinRoles.Sales);
        db.UserRoles.Should().Contain(r => r.FinRole == DemoCompanyProfile.FinRoles.Ceo);
        db.UserRoles.Should().Contain(r => r.FinRole == DemoCompanyProfile.FinRoles.Accountant);
    }

    [Fact]
    public void CostAndDimensionSeed_IsIdempotent()
    {
        using var db = NewDb();
        var objBefore = db.CostObjects.Count();
        var costBefore = db.ProductCosts.Count();
        var compBefore = db.CostComponents.Count();
        var roleBefore = db.UserRoles.Count();
        var voucherBefore = db.Vouchers.Count();

        FinDbSeeder.Seed(db); // 再跑一次

        db.CostObjects.Should().HaveCount(objBefore);
        db.ProductCosts.Should().HaveCount(costBefore);
        db.CostComponents.Should().HaveCount(compBefore);
        db.UserRoles.Should().HaveCount(roleBefore);
        db.Vouchers.Should().HaveCount(voucherBefore);
    }
}
