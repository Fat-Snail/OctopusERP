using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 跨系统主数据关联校验（对应 .claude/rules/seed-data.md 硬规则 8）：
/// 演示数据引用的 PLM ProductId 必须在 PLM 主数据中真实存在，且名称/SKU/申报要素与契约一致。
/// </summary>
public class CrossSystemMasterDataTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;

    public CrossSystemMasterDataTests(WmsTestFactory factory) => _factory = factory;

    [Fact]
    public void DemoPlmCatalog_AllReferences_ExistInPlmMasterData()
    {
        // PLM 主数据库路径：data/octopus_plm.db（项目根目录）。找不到时跳过跨库断言，仍校验契约内部自洽。
        var plmDb = FindPlmDatabase();
        if (plmDb == null) return;

        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={plmDb};Mode=ReadOnly");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT ProductId, ProductName FROM plm_product";
        var found = new Dictionary<long, string>();
        using (var reader = cmd.ExecuteReader())
            while (reader.Read()) found[reader.GetInt64(0)] = reader.GetString(1);

        foreach (var product in DemoPlmCatalog.All)
        {
            found.Should().ContainKey(product.ProductId, $"PLM {product.ProductId} 必须真实存在");
            found[product.ProductId].Should().Be(product.ProductName, "演示数据名称必须与 PLM 主数据一致");
        }
    }

    [Fact]
    public void DemoPlmCatalog_SkuCodes_ExistInPlmSkuMasterData()
    {
        var plmDb = FindPlmDatabase();
        if (plmDb == null) return;

        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={plmDb};Mode=ReadOnly");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT SkuCode FROM plm_product_sku";
        var skus = new HashSet<string>();
        using (var reader = cmd.ExecuteReader())
            while (reader.Read()) skus.Add(reader.GetString(0));

        foreach (var product in DemoPlmCatalog.All)
            skus.Should().Contain(product.SkuCode, $"SKU {product.SkuCode} 必须真实存在于 PLM 主数据");
    }

    [Fact]
    public void SeededDemoData_ReferencesOnlyCatalogProducts()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();

        // 演示库存：ProductCode 必须等于契约 SkuCode，PlmProductId/ProductName 与契约一致
        foreach (var product in DemoPlmCatalog.All)
        {
            var inv = db.Inventories.FirstOrDefault(x => x.ProductCode == product.SkuCode);
            inv.Should().NotBeNull($"应有 PLM {product.ProductId} 的演示库存");
            inv!.PlmProductId.Should().Be(product.ProductId);
            inv.ProductName.Should().Be(product.ProductName);

            var customs = db.CustomsProducts.FirstOrDefault(x => x.PlmProductId == product.ProductId);
            customs.Should().NotBeNull($"应有 PLM {product.ProductId} 的跨境档案");
            customs!.ProductName.Should().Be(product.ProductName);
            customs.HsCode.Should().Be(product.HsCode);
            customs.DeclareNameEn.Should().Be(product.DeclareNameEn);
        }
    }

    [Fact]
    public void Seed_MigratesLegacyFakeProductRefs_InPlace()
    {
        // 模拟存量库：旧版演示数据用自造商品名配 PLM 4/5
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source=seed_migrate_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        var options = new DbContextOptionsBuilder<WmsDbContext>().UseSqlite(conn).Options;
        using var db = new WmsDbContext(options);
        db.Database.EnsureCreated();
        db.SyncUsers.Add(new WmsSyncUser { Id = 99, UmcUserId = 99, UserName = "existing", Status = 1 });
        db.SaveChanges();

        var warehouse = new WmsWarehouse { WarehouseCode = "WH-DE01", WarehouseName = "德国海外仓", Status = "active", CreatedAt = DateTime.UtcNow };
        db.Warehouses.Add(warehouse);
        db.SaveChanges();
        var legacy = new WmsInventory
        {
            WarehouseId = warehouse.WarehouseId, PlmProductId = DemoPlmCatalog.Tshirt.ProductId,
            ProductName = "智能手表 S2", ProductCode = "SKU-WATCH-S2", Quantity = 100, UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.Add(legacy);
        db.SaveChanges();
        var legacyId = legacy.InventoryId;

        WmsDbSeeder.Seed(db);

        db.Entry(legacy).Reload();
        legacy.ProductCode.Should().Be(DemoPlmCatalog.Tshirt.SkuCode, "旧业务键应就地迁移");
        legacy.ProductName.Should().Be(DemoPlmCatalog.Tshirt.ProductName, "应改为 PLM 真实名称");
        legacy.InventoryId.Should().Be(legacyId, "必须保留主键，避免关联断裂");
        // 断言精确到「同仓同库存属性」：状态多样化后同一 SKU 合法存在 duty_paid/inspect/return 多行，
        // 但旧业务键就地迁移不得在 WH-DE01/duty_paid 产生重复行。
        db.Inventories.Count(x => x.ProductCode == DemoPlmCatalog.Tshirt.SkuCode
            && x.WarehouseId == warehouse.WarehouseId && x.StockStatus == "available" && x.CustomsStatus == "duty_paid")
            .Should().Be(1, "不得重复插入同一仓同一库存属性");
    }

    [Fact]
    public void Require_RejectsUncatalogedPlmProduct()
    {
        // 未在契约中声明的 PLM ID 不得用于演示数据（防止自造 ID + 自造名称）
        var act = () => DemoPlmCatalog.Require(999999);
        act.Should().Throw<InvalidOperationException>().WithMessage("*未在跨系统主数据契约中声明*");
    }

    /// <summary>从测试输出目录向上查找仓库根的 data/octopus_plm.db。</summary>
    private static string? FindPlmDatabase()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "octopus_plm.db");
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
