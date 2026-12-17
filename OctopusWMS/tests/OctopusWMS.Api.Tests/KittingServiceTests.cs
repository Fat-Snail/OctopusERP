using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// YE-28 物料齐套：BOM 卷积 + 可用库存比对 + 项数口径齐套率 + 缺料清单 + 存量编码自愈。
/// </summary>
public class KittingServiceTests
{
    private static SqliteConnection NewDb(out WmsDbContext db)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<WmsDbContext>().UseSqlite(conn).Options;
        db = new WmsDbContext(options);
        db.Database.EnsureCreated();
        return conn;
    }

    private static WmsWarehouse PlantWarehouse(WmsDbContext db)
    {
        var wh = new WmsWarehouse
        {
            WarehouseCode = "WH-003", WarehouseName = "原材料仓",
            Status = "active", CreatedAt = DateTime.UtcNow,
        };
        db.Warehouses.Add(wh);
        db.SaveChanges();
        return wh;
    }

    private static void PlantInventory(WmsDbContext db, long whId, string code, string name,
        decimal qty, string stockStatus = "available", string customs = "none",
        decimal locked = 0m, string? productCode = "MAT-EY-XXX")
    {
        db.Inventories.Add(new WmsInventory
        {
            WarehouseId = whId, ProductName = name, ProductCode = productCode,
            Spec = $"{code} · 规格", Unit = "个",
            StockStatus = stockStatus, CustomsStatus = customs,
            StockDimensionsPinned = true, Quantity = qty,
            LockedQuantity = locked, SafetyStock = 0, UpdatedAt = DateTime.UtcNow,
        });
    }

    [Fact]
    public async Task Compute_WithFullSeededStock_AllThreeSkusComplete()
    {
        using var conn = NewDb(out var db);
        var wh = PlantWarehouse(db);
        WmsDbSeeder.SeedMaterialInventoryForKitting(db);
        db.SaveChanges();
        var svc = new KittingService(db);

        foreach (var mfg in DemoCompanyProfile.Manufacturing)
        {
            var qty = DemoCompanyProfile.ProductionOrders.First(w => w.SkuCode == mfg.SkuCode).PlannedQty;
            var result = await svc.ComputeAsync(mfg.SkuCode, qty);
            result.Complete.Should().BeTrue($"{mfg.SkuCode} 采购量应覆盖 BOM 毛需求");
            result.Rate.Should().Be(1m);
            result.TotalLines.Should().Be(mfg.Lines.Length);
            result.Shortages.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Compute_WithLargeQuantity_ReportsShortages()
    {
        using var conn = NewDb(out var db);
        var wh = PlantWarehouse(db);
        WmsDbSeeder.SeedMaterialInventoryForKitting(db);
        db.SaveChanges();
        var svc = new KittingService(db);

        // 放大 10 倍必然缺料；验证缺料清单按项数给出、齐套率 < 1。
        var result = await svc.ComputeAsync("MC-FRXX-LM-054-A", 5000m);
        result.Complete.Should().BeFalse();
        result.Rate.Should().BeLessThan(1m);
        result.Shortages.Should().NotBeEmpty();
        result.Shortages.Should().OnlyContain(l => l.Shortage > 0 && !l.Satisfied);
    }

    [Fact]
    public async Task Compute_AppliesLossRateInGrossRequirement()
    {
        using var conn = NewDb(out var db);
        var wh = PlantWarehouse(db);
        // MAT-EY-001: 单机 1 只，损耗 3%；1000 只 → 毛需求 1030。
        PlantInventory(db, wh.WarehouseId, "MAT-EY-001", "盲盒外壳", 2000m, productCode: "MAT-EY-001");
        PlantInventory(db, wh.WarehouseId, "MAT-EY-002", "内托", 2000m, productCode: "MAT-EY-002");
        PlantInventory(db, wh.WarehouseId, "MAT-EY-003", "贴纸", 4000m, productCode: "MAT-EY-003");
        db.SaveChanges();
        var svc = new KittingService(db);

        var result = await svc.ComputeAsync("MC-FRXX-LM-054-A", 1000m);
        var line = result.Lines.Single(l => l.MaterialCode == "MAT-EY-001");
        line.Required.Should().Be(Math.Round(1m * 1.03m * 1000m, 2));
        line.Satisfied.Should().BeTrue();
    }

    [Fact]
    public async Task Compute_UsableStockExcludesInspectionBondedAndLocked()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);
        var whId = db.Warehouses.First().WarehouseId;
        // 待检 1000 + 保税 1000 + 可用锁定 1000 + 真正可用仅 10：应判定缺料。
        db.Inventories.AddRange(
            new WmsInventory { WarehouseId = whId, ProductCode = "MAT-EY-001", Spec = "MAT-EY-001", StockStatus = "inspect", CustomsStatus = "none", Quantity = 1000, StockDimensionsPinned = true, UpdatedAt = DateTime.UtcNow },
            new WmsInventory { WarehouseId = whId, ProductCode = "MAT-EY-001", Spec = "MAT-EY-001", StockStatus = "available", CustomsStatus = "bonded", Quantity = 1000, StockDimensionsPinned = true, UpdatedAt = DateTime.UtcNow },
            new WmsInventory { WarehouseId = whId, ProductCode = "MAT-EY-001", Spec = "MAT-EY-001", StockStatus = "available", CustomsStatus = "none", Quantity = 1000, LockedQuantity = 990, StockDimensionsPinned = true, UpdatedAt = DateTime.UtcNow });
        db.SaveChanges();

        var result = await new KittingService(db).ComputeAsync("MC-FRXX-LM-054-A", 20m); // 毛需求 20.6 > 可用 10
        var line = result.Lines.Single(l => l.MaterialCode == "MAT-EY-001");
        line.Available.Should().Be(10);
        line.Satisfied.Should().BeFalse();
    }

    [Fact]
    public async Task Compute_LegacySpecPrefixFallback_WhenProductCodeEmpty()
    {
        using var conn = NewDb(out var db);
        PlantWarehouse(db);
        var whId = db.Warehouses.First().WarehouseId;
        // 存量库 ProductCode 空、编码塞在 Spec 前缀 —— KittingService 应兜底识别。
        PlantInventory(db, whId, "MAT-EY-001", "盲盒", 3000m, productCode: null);
        db.SaveChanges();

        var result = await new KittingService(db).ComputeAsync("MC-FRXX-LM-054-A", 1m);
        result.Lines.Single(l => l.MaterialCode == "MAT-EY-001").Available.Should().Be(3000);
    }

    [Fact]
    public void SeedMaterialInventory_BackfillsProductCode_AndIsIdempotent()
    {
        using var conn = NewDb(out var db);
        var wh = PlantWarehouse(db);
        // 存量行：Spec 前缀 MAT-EY-009、ProductCode 空 —— 自愈应回填。
        var legacy = new WmsInventory
        {
            WarehouseId = wh.WarehouseId, ProductName = "存量贴纸", Spec = "MAT-EY-009 · 高效贴纸",
            Unit = "张", StockStatus = "available", CustomsStatus = "none", Quantity = 50,
            StockDimensionsPinned = true, UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.Add(legacy);
        db.SaveChanges();

        WmsDbSeeder.SeedMaterialInventoryForKitting(db);
        db.SaveChanges();
        WmsDbSeeder.SeedMaterialInventoryForKitting(db);
        db.SaveChanges();

        db.Inventories.Single(x => x.InventoryId == legacy.InventoryId).ProductCode.Should().Be("MAT-EY-009");
        var codes = DemoCompanyProfile.Purchases.Where(p => p.Status == "approved")
            .SelectMany(p => p.Lines).Select(l => l.MaterialCode).Distinct().ToArray();
        foreach (var code in codes)
            db.Inventories.Count(x => x.WarehouseId == wh.WarehouseId && x.ProductCode == code
                                      && x.StockStatus == "available" && x.CustomsStatus == "none")
                .Should().Be(1, $"{code} 播种后应恰好一行，重复 seed 不建新行");
    }

    [Fact]
    public async Task Compute_UnknownSku_ReturnsEmptyCompleteResult()
    {
        using var conn = NewDb(out var db);
        var result = await new KittingService(db).ComputeAsync("NO-BOM-SKU", 10m);
        result.TotalLines.Should().Be(0);
        result.Complete.Should().BeTrue();
        result.Lines.Should().BeEmpty();
    }
}
