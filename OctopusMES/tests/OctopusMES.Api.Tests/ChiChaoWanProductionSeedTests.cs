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
            // 演示当前日期 2026-12-18 未到计划开工日：已排产待开工，无完工数
            wo.Status.Should().Be("scheduled");
            wo.PlannedQty.Should().Be(spec.PlannedQty);
            wo.CompletedQty.Should().Be(0);
            wo.ActualStart.Should().BeNull();
            wo.ActualEnd.Should().BeNull();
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
                // 未开工：工序待开始，报工数/停机为 0，操作工为计划指派
                process.Status.Should().Be("pending");
                process.StandardCycleSec.Should().Be(op.CycleSec);
                process.ActualCycleSec.Should().Be(report.ActualCycleSec);
                process.QualifiedQty.Should().Be(report.QualifiedQty);
                process.DefectQty.Should().Be(report.DefectQty);
                process.ReworkQty.Should().Be(report.ReworkQty);
                process.DowntimeMinutes.Should().Be(report.DowntimeMinutes);
                process.OperatorName.Should().Be(report.OperatorName);
                process.StartedAt.Should().BeNull();
                process.FinishedAt.Should().BeNull();
            }

            // 未开工：全部工序合格数为 0，与工单完工数一致
            wo.Processes.Sum(p => p.QualifiedQty).Should().Be(wo.CompletedQty);
        }
    }

    [Fact]
    public void SeedProduction_LeavesLeadTimeAndVarianceEmptyUntilStarted()
    {
        using var conn = NewDb(out var db);
        MesDbSeeder.SeedChiChaoWanProduction(db);

        foreach (var spec in DemoCompanyProfile.ProductionOrders)
        {
            var wo = db.WorkOrders.Single(w => w.WorkOrderCode == spec.Code);
            wo.Status.Should().Be(DemoCompanyProfile.WorkOrderStatusScheduled);
            // 待开工无实际起止 → 时效指标为空（不能凭空出现“已完工”周期/偏差）
            wo.LeadTimeHr.Should().BeNull();
            wo.ScheduleVarianceHr.Should().BeNull();
            wo.PlannedStart.Should().Be(DateTime.Parse(spec.PlannedStart, System.Globalization.CultureInfo.InvariantCulture));
            wo.PlannedEnd.Should().Be(DateTime.Parse(spec.PlannedEnd, System.Globalization.CultureInfo.InvariantCulture));
        }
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
        // 计划产量必须覆盖 OMS 已成交订单数量，否则开工生产后销售出库无货可发
        foreach (var order in DemoCompanyProfile.LiSiOrders)
        {
            var produced = DemoCompanyProfile.ProductionOrders
                .Where(w => w.SkuCode == order.SkuCode)
                .Sum(w => w.PlannedQty);
            produced.Should().BeGreaterThanOrEqualTo(order.Quantity,
                $"{order.ExternalOrderNo} 需要 {order.Quantity}，生产仅 {produced}");
        }
    }

    [Fact]
    public void Reconcile_FixesLegacyCompletedStatusOnExistingDatabase()
    {
        using var conn = NewDb(out var db);
        MesDbSeeder.SeedChiChaoWanProduction(db);
        MesDbSeeder.SeedChiChaoWanScheduling(db);

        // 模拟存量库：旧种子把 WO-EY-001 写成已完成 + 完工 500 + 工序报工 + 生产订单 completed
        var wo = db.WorkOrders.Include(w => w.Processes).Single(w => w.WorkOrderCode == "WO-EY-001");
        wo.Status = "completed";
        wo.CompletedQty = 500m;
        wo.ActualStart = new DateTime(2026, 12, 28);
        wo.ActualEnd = new DateTime(2027, 1, 14);
        wo.LeadTimeHr = 408d;
        wo.ScheduleVarianceHr = -24d;
        foreach (var proc in wo.Processes)
        {
            proc.Status = "completed";
            proc.QualifiedQty = 500m;
            proc.StartedAt = new DateTime(2026, 12, 28);
            proc.FinishedAt = new DateTime(2027, 1, 14);
        }
        var order = db.ProductionOrders.Single(o => o.ProductionOrderCode == "PRD-WO-EY-001");
        order.Status = "completed";
        order.CompletedQty = 500m;
        db.SaveChanges();

        MesDbSeeder.ReconcileChiChaoWanWorkOrderState(db);

        var fixedWo = db.WorkOrders.Include(w => w.Processes).Single(w => w.WorkOrderCode == "WO-EY-001");
        fixedWo.Status.Should().Be("scheduled");
        fixedWo.CompletedQty.Should().Be(0);
        fixedWo.ActualStart.Should().BeNull();
        fixedWo.LeadTimeHr.Should().BeNull();
        fixedWo.Processes.Should().OnlyContain(p => p.Status == "pending" && p.QualifiedQty == 0 && p.StartedAt == null);
        var fixedOrder = db.ProductionOrders.Single(o => o.ProductionOrderCode == "PRD-WO-EY-001");
        fixedOrder.Status.Should().Be("released");
        db.OperationTasks.Where(t => t.ProductionOrderId == fixedOrder.ProductionOrderId)
            .Should().OnlyContain(t => t.Status == "pending" && t.CompletedQty == 0 && t.ActualStart == null);

        // 幂等：再执行一次不变
        MesDbSeeder.ReconcileChiChaoWanWorkOrderState(db);
        db.WorkOrders.Single(w => w.WorkOrderCode == "WO-EY-001").Status.Should().Be("scheduled");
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
