using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusMES.Api.Persistence;
using OctopusMES.Api.Services;

namespace OctopusMES.Api.Tests;

/// <summary>
/// YE-28 排产查询：按 SKU 反查 MesWorkOrder 时间轴 + 聚合最早开工/最晚完工 + 存量 Spec 兜底。
/// </summary>
public class ProductionScheduleQueryServiceTests
{
    private static SqliteConnection NewSeededDb(out MesDbContext db)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<MesDbContext>().UseSqlite(conn).Options;
        db = new MesDbContext(options);
        db.Database.EnsureCreated();
        MesDbSeeder.Seed(db);
        return conn;
    }

    [Fact]
    public async Task Query_BySku_ReturnsWorkOrderTimeline()
    {
        using var conn = NewSeededDb(out var db);
        var svc = new ProductionScheduleQueryService(db);

        var result = await svc.QueryAsync("MC-FRXX-LM-054-A");
        result.HasSchedule.Should().BeTrue();
        result.WorkOrderCount.Should().Be(1);
        result.Orders.Should().ContainSingle(o => o.WorkOrderCode == "WO-EY-001");
        result.Orders[0].PlannedQty.Should().Be(500);
        result.TimelineStatus.Should().Be("scheduled"); // 已排产待开工（计划 2026-12-28 开工）
    }

    [Fact]
    public async Task Query_AggregatesEarliestStartAndLatestEnd()
    {
        using var conn = NewSeededDb(out var db);
        var svc = new ProductionScheduleQueryService(db);
        var spec = DemoCompanyProfile.ProductionOrders.First(w => w.SkuCode == "MC-FRXX-LM-054-A");

        var result = await svc.QueryAsync("MC-FRXX-LM-054-A");
        result.EarliestStart.Should().Be(DateTime.Parse(spec.PlannedStart, System.Globalization.CultureInfo.InvariantCulture));
        result.LatestEnd.Should().Be(DateTime.Parse(spec.PlannedEnd, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Query_MultipleWorkOrdersSameSku_AggregatesAcrossAll()
    {
        using var conn = NewSeededDb(out var db);
        var svc = new ProductionScheduleQueryService(db);
        var plmId = DemoCompanyProfile.ProductIdFor("TQ-ETWJ-QC-044-1");
        db.WorkOrders.AddRange(
            new MesWorkOrder { WorkOrderCode = "WO-T-A", PlmProductId = plmId, ProductName = "霹雳赛车", Spec = "TQ-ETWJ-QC-044-1 · A", PlannedQty = 50, Status = "scheduled", PlannedStart = new DateTime(2027, 1, 10), PlannedEnd = new DateTime(2027, 1, 20), CreatedBy = 1, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
            new MesWorkOrder { WorkOrderCode = "WO-T-B", PlmProductId = plmId, ProductName = "霹雳赛车", Spec = "TQ-ETWJ-QC-044-1 · B", PlannedQty = 50, Status = "in_progress", PlannedStart = new DateTime(2027, 1, 5), PlannedEnd = new DateTime(2027, 1, 25), ActualStart = new DateTime(2027, 1, 6), CreatedBy = 1, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        db.SaveChanges();

        var result = await svc.QueryAsync("TQ-ETWJ-QC-044-1");
        result.WorkOrderCount.Should().BeGreaterThanOrEqualTo(2);
        result.Orders.Should().Contain(o => o.WorkOrderCode == "WO-T-A");
        result.Orders.Should().Contain(o => o.WorkOrderCode == "WO-T-B");
        // seeder 已有 WO-EY-002（开工 2026-12-28），聚合取全部工单最早/最晚。
        var seedSpec = DemoCompanyProfile.ProductionOrders.First(w => w.SkuCode == "TQ-ETWJ-QC-044-1");
        result.EarliestStart.Should().Be(DateTime.Parse(seedSpec.PlannedStart, System.Globalization.CultureInfo.InvariantCulture));
        result.LatestEnd.Should().Be(new DateTime(2027, 1, 25));
        result.TimelineStatus.Should().Be("in_progress");
    }

    [Fact]
    public async Task Query_LegacySpecPrefixFallback_WhenPlmIdMismatch()
    {
        using var conn = NewSeededDb(out var db);
        var svc = new ProductionScheduleQueryService(db);
        // 人工工单 PlmProductId 未对齐契约，但 Spec 前缀是 SKU —— 应兜底识别。
        db.WorkOrders.Add(new MesWorkOrder
        {
            WorkOrderCode = "WO-LEGACY", PlmProductId = 999999, ProductName = "存量盲盒",
            Spec = "MC-FRXX-LM-054-A · 旧工单", PlannedQty = 10, Status = "scheduled",
            PlannedStart = new DateTime(2027, 2, 1), PlannedEnd = new DateTime(2027, 2, 5),
            CreatedBy = 1, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        });
        db.SaveChanges();

        var result = await svc.QueryAsync("MC-FRXX-LM-054-A");
        result.Orders.Should().Contain(o => o.WorkOrderCode == "WO-LEGACY");
    }

    [Fact]
    public async Task Query_ImportedSku_ResolvesViaBomComponentAndProductCode()
    {
        using var conn = NewSeededDb(out var db);
        // 独立站导入商品：SPU 产品 SP-TL-604 的 BOM 由 SKU 组成，工单挂 PlmProductId=20016
        db.Products.Add(new MesProduct { ProductId = 20016, ProductCode = "SP-TL-604", ProductName = "20V 无刷锂电冲击钻套装" });
        db.Boms.Add(new MesBom { BomId = 90016, ProductId = 20016, BomCode = "BOM-SP-TL-604", Version = "1.0", Status = "active" });
        db.BomItems.Add(new MesBomItem { BomItemId = 90161, BomId = 90016, LineNo = 1, MaterialCode = "SP-TL-604-1BAT", MaterialName = "单电版", Quantity = 1 });
        db.WorkOrders.Add(new MesWorkOrder
        {
            WorkOrderId = 93016, WorkOrderCode = "WO-SP-TL-604-001", PlmProductId = 20016,
            ProductName = "20V 无刷锂电冲击钻套装", Spec = "2 SKU / 6 MOQ", PlannedQty = 172,
            Status = "pending", PlannedStart = new DateTime(2026, 12, 30),
            CreatedBy = 1, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        });
        db.SaveChanges();

        var result = await new ProductionScheduleQueryService(db).QueryAsync("SP-TL-604-1BAT");
        result.HasSchedule.Should().BeTrue();
        result.Orders.Should().ContainSingle(o => o.WorkOrderCode == "WO-SP-TL-604-001");
        result.TimelineStatus.Should().Be("scheduled");
    }

    [Fact]
    public async Task Query_UnknownSku_ReturnsEmptyNoSchedule()
    {
        using var conn = NewSeededDb(out var db);
        var result = await new ProductionScheduleQueryService(db).QueryAsync("NO-SUCH-SKU");
        result.HasSchedule.Should().BeFalse();
        result.WorkOrderCount.Should().Be(0);
        result.EarliestStart.Should().BeNull();
        result.TimelineStatus.Should().BeNull();
    }
}
