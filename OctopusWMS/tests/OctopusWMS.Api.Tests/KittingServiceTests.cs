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
    public async Task Compute_UnknownSku_ReturnsNoBomNotComplete()
    {
        using var conn = NewDb(out var db);
        var result = await new KittingService(db).ComputeAsync("NO-BOM-SKU", 10m);
        result.TotalLines.Should().Be(0);
        result.HasBom.Should().BeFalse();
        result.Complete.Should().BeFalse("无 BOM 不等于齐套，否则会出现 0%（0/0）却显示「全部齐套」");
        result.Lines.Should().BeEmpty();
    }

    private sealed class FakeBomSource(BomLookupResult result) : IBomSource
    {
        public Task<BomLookupResult> LookupAsync(string skuCode, CancellationToken ct = default)
            => Task.FromResult(result);
    }

    [Fact]
    public async Task Compute_ImportedSku_FallsBackToBomSource()
    {
        using var conn = NewDb(out var db);
        var wh = PlantWarehouse(db);
        // 导入商品：演示档案没有它，BOM 来自 MES 内部接口（组件 = 该 SPU 下的 SKU 库存行）
        PlantInventory(db, wh.WarehouseId, "SP-TL-604-1BAT", "冲击钻套装 单电版", 390m, productCode: "SP-TL-604-1BAT");
        PlantInventory(db, wh.WarehouseId, "SP-TL-604-2BAT", "冲击钻套装 双电版", 470m, productCode: "SP-TL-604-2BAT");
        db.SaveChanges();

        var bom = new BomLookupResult(true, "BOM-SP-TL-604", [
            new BomComponent("SP-TL-604-1BAT", "冲击钻套装 单电版", 1m, 0m),
            new BomComponent("SP-TL-604-2BAT", "冲击钻套装 双电版", 1m, 0m),
        ]);
        var svc = new KittingService(db, new FakeBomSource(bom));

        var result = await svc.ComputeAsync("SP-TL-604-1BAT", 10m);
        result.HasBom.Should().BeTrue();
        result.TotalLines.Should().Be(2);
        result.SatisfiedLines.Should().Be(2);
        result.Complete.Should().BeTrue();
        result.Rate.Should().Be(1m);
        result.Lines.Should().Contain(l => l.MaterialCode == "SP-TL-604-1BAT" && l.Available == 390m);
    }

    [Fact]
    public async Task Compute_ImportedSku_ShortageFromBomSource()
    {
        using var conn = NewDb(out var db);
        var wh = PlantWarehouse(db);
        PlantInventory(db, wh.WarehouseId, "SP-CH-512-65W-BLK", "氮化镓快充头", 5m, productCode: "SP-CH-512-65W-BLK");
        db.SaveChanges();

        var bom = new BomLookupResult(true, "BOM-SP-CH-512", [
            new BomComponent("SP-CH-512-65W-BLK", "氮化镓快充头", 1m, 0m),
        ]);
        var result = await new KittingService(db, new FakeBomSource(bom)).ComputeAsync("SP-CH-512-65W-BLK", 20m);
        result.HasBom.Should().BeTrue();
        result.Complete.Should().BeFalse();
        result.Rate.Should().Be(0m);
        result.Shortages.Should().ContainSingle(s => s.MaterialCode == "SP-CH-512-65W-BLK" && s.Shortage == 15m);
    }

    [Fact]
    public async Task Compute_BomSourceNotFound_IsNoBom()
    {
        using var conn = NewDb(out var db);
        var svc = new KittingService(db, new FakeBomSource(new BomLookupResult(false, null, [])));
        var result = await svc.ComputeAsync("MI14-256-12", 1m);
        result.HasBom.Should().BeFalse();
        result.Complete.Should().BeFalse();
        result.TotalLines.Should().Be(0);
    }
}
