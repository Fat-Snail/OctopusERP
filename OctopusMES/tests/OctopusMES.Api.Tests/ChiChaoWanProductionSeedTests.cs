using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusMES.Api.Persistence;

namespace OctopusMES.Api.Tests;

/// <summary>
/// 易潮玩生产工单 + 工序报工种子：契约固定 ID、工艺路线展开、报工数量与时效指标、幂等、
/// 以及"采购齐套"约束（生产需求量不得超过累计采购量）。
/// </summary>
public class ChiChaoWanProductionSeedTests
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
    public void SeedProduction_PlantsWorkOrders_WithFixedIdsAndProcessReports()
    {
        using var conn = NewDb(out var db);
        MesDbSeeder.SeedChiChaoWanProduction(db);

        foreach (var spec in DemoCompanyProfile.ProductionOrders)
        {
            var wo = db.WorkOrders.Include(w => w.Processes)
                .Single(w => w.WorkOrderCode == spec.Code);

            wo.WorkOrderId.Should().Be(DemoCompanyProfile.WorkOrderIdFor(spec.Code));
            wo.PlmProductId.Should().Be(DemoCompanyProfile.ProductIdFor(spec.SkuCode));
            wo.Status.Should().Be("completed");
            wo.PlannedQty.Should().Be(spec.PlannedQty);
            wo.CompletedQty.Should().Be(spec.CompletedQty);
            wo.Unit.Should().Be(DemoCompanyProfile.ProductUnitFor(spec.SkuCode));
            wo.WorkshopName.Should().Be(spec.Workshop);

            // 工序按契约工艺路线展开，报工数量与操作工落库
            var mfg = DemoCompanyProfile.Manufacturing.Single(m => m.SkuCode == spec.SkuCode);
            wo.Processes.Should().HaveCount(mfg.Operations.Length);
            wo.Processes.Select(p => p.StepOrder).Should().BeInAscendingOrder();

            foreach (var report in spec.Reports)
            {
                var op = mfg.Operations.Single(o => o.Code == report.OperationCode);
                var process = wo.Processes.Single(p => p.ProcessName == op.Name);
                process.WorkCenter.Should().Be(DemoCompanyProfile.WorkCenterFor(op.Capability));
                process.Status.Should().Be("completed");
                process.StandardCycleSec.Should().Be(op.CycleSec);
                process.ActualCycleSec.Should().Be(report.ActualCycleSec);
                process.QualifiedQty.Should().Be(report.QualifiedQty);
                process.DefectQty.Should().Be(report.DefectQty);
                process.ReworkQty.Should().Be(report.ReworkQty);
                process.DowntimeMinutes.Should().Be(report.DowntimeMinutes);
                process.OperatorName.Should().Be(report.OperatorName);
                process.StartedAt.Should().NotBeNull();
                process.FinishedAt.Should().NotBeNull();
            }

            // 末道工序合格数 = 工单完工数（入库口径一致）
            wo.Processes.OrderBy(p => p.StepOrder).Last().QualifiedQty.Should().Be(wo.CompletedQty);
        }
    }

    [Fact]
    public void SeedProduction_ComputesLeadTimeAndScheduleVariance()
    {
        using var conn = NewDb(out var db);
        MesDbSeeder.SeedChiChaoWanProduction(db);

        var blindBox = db.WorkOrders.Single(w => w.WorkOrderCode == "WO-EY-001");
        blindBox.LeadTimeHr.Should().BeGreaterThan(0);
        // 实际完工 2027-01-14 早于计划 2027-01-15 → 负偏差（提前）
        blindBox.ScheduleVarianceHr.Should().BeLessThan(0);

        var doll = db.WorkOrders.Single(w => w.WorkOrderCode == "WO-EY-003");
        // 实际完工 2027-01-09 晚于计划 2027-01-08 → 正偏差（逾期）
        doll.ScheduleVarianceHr.Should().BeGreaterThan(0);
    }

    [Fact]
    public void SeedProduction_IsIdempotent()
    {
        using var conn = NewDb(out var db);
        MesDbSeeder.SeedChiChaoWanProduction(db);
        MesDbSeeder.SeedChiChaoWanProduction(db);

        db.WorkOrders.Count(w => w.WorkOrderCode.StartsWith("WO-EY-"))
            .Should().Be(DemoCompanyProfile.ProductionOrders.Length);
        db.WorkOrderProcesses.Count(p => p.WorkOrder!.WorkOrderCode.StartsWith("WO-EY-"))
            .Should().Be(DemoCompanyProfile.ProductionOrders.Sum(w => w.Reports.Length));
    }

    [Fact]
    public void ProductionQuantities_MatchConfirmedSalesOrders()
    {
        // 产量必须覆盖 OMS 已成交订单数量，否则销售出库无货可发
        foreach (var order in DemoCompanyProfile.LiSiOrders)
        {
            var produced = DemoCompanyProfile.ProductionOrders
                .Where(w => w.SkuCode == order.SkuCode)
                .Sum(w => w.CompletedQty);
            produced.Should().BeGreaterThanOrEqualTo(order.Quantity,
                $"{order.ExternalOrderNo} 需要 {order.Quantity}，生产仅 {produced}");
        }
    }

    [Fact]
    public void AllMaterials_AreKitCompleteForProduction()
    {
        // 每种 BOM 物料的累计采购量必须覆盖全部工单需求量（含损耗），否则生产无法齐套
        foreach (var material in DemoCompanyProfile.Materials)
        {
            var required = DemoCompanyProfile.TotalMaterialRequirement(material.Code);
            if (required <= 0) continue; // 未被 BOM 引用

            DemoCompanyProfile.TotalMaterialPurchased(material.Code)
                .Should().BeGreaterThanOrEqualTo(required,
                    $"{material.Code} {material.Name} 需求 {required}，采购仅 {DemoCompanyProfile.TotalMaterialPurchased(material.Code)}");
            DemoCompanyProfile.IsMaterialKitComplete(material.Code).Should().BeTrue();
        }
    }
}
