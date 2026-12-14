using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 阶段 3.1：库存双维度集中派生、D3 存量回填、人工复核清单。
/// </summary>
public class StockDimensionDualWriteTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public StockDimensionDualWriteTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private WmsDbContext NewDb() => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<WmsDbContext>();

    [Theory]
    [InlineData("duty_paid", "available", "duty_paid")]
    [InlineData("bonded", "available", "bonded")]
    [InlineData("inspect", "inspect", "none")]
    [InlineData("defect", "defect", "none")]
    [InlineData("return", "return", "none")]
    public async Task NewInventory_DerivesDimensionsFromStockType(
        string stockType, string expectedQuality, string expectedCustoms)
    {
        using var db = NewDb();
        var wh = await db.Warehouses.FirstAsync();
        var inv = new WmsInventory
        {
            WarehouseId = wh.WarehouseId, ProductName = $"双维度-{stockType}-{Guid.NewGuid():N}",
            StockType = stockType, Quantity = 1, UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.Add(inv);
        await db.SaveChangesAsync();

        inv.StockStatus.Should().Be(expectedQuality);
        inv.CustomsStatus.Should().Be(expectedCustoms);
    }

    [Fact]
    public async Task StockTypeChange_RederivesDimensions()
    {
        using var db = NewDb();
        var wh = await db.Warehouses.FirstAsync();
        var inv = new WmsInventory
        {
            WarehouseId = wh.WarehouseId, ProductName = $"重派生-{Guid.NewGuid():N}",
            StockType = StockTypes.Bonded, Quantity = 1, UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.Add(inv);
        await db.SaveChangesAsync();
        inv.CustomsStatus.Should().Be(CustomsStatuses.Bonded);

        // FIX-05 语义：清关放行 bonded → duty_paid，双维度应跟着重派生。
        inv.StockType = StockTypes.DutyPaid;
        await db.SaveChangesAsync();
        inv.StockStatus.Should().Be(StockStatuses.Available);
        inv.CustomsStatus.Should().Be(CustomsStatuses.DutyPaid);
    }

    [Fact]
    public async Task NonStockTypeChange_DoesNotOverwriteBackfilledCustomsStatus()
    {
        using var db = NewDb();
        var wh = await db.Warehouses.FirstAsync();
        var inv = new WmsInventory
        {
            WarehouseId = wh.WarehouseId, ProductName = $"保留推断-{Guid.NewGuid():N}",
            StockType = StockTypes.Defect, Quantity = 1, UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.Add(inv);
        await db.SaveChangesAsync();

        // 模拟 D3 回填把不良品推断为 bonded（raw SQL 绕过派生）。
        // 用 EF 执行以正确管理连接生命周期——手动 Open/Close 会销毁 SQLite 共享内存库。
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE wms_inventory SET CustomsStatus='bonded' WHERE InventoryId={0}", inv.InventoryId);
        // raw SQL 改了库但 tracker 仍是旧值，必须 Clear 后重新加载，否则 SaveChanges 会用旧值覆盖。
        db.ChangeTracker.Clear();
        var reloaded = await db.Inventories.FirstAsync(x => x.InventoryId == inv.InventoryId);

        // 只改数量（不改 StockType），派生不得把 bonded 冲回 none。
        reloaded.Quantity = 99;
        await db.SaveChangesAsync();
        var after = await db.Inventories.AsNoTracking().FirstAsync(x => x.InventoryId == inv.InventoryId);
        after.CustomsStatus.Should().Be(CustomsStatuses.Bonded,
            "D3 回填的推断值必须保留，派生只在 StockType 变更时触发");
    }

    [Fact]
    public async Task Backfill_D3InfersCustomsFromWarehouseRegime_AndIsIdempotent()
    {
        using var db = NewDb();
        // 找一个保税仓（1210）和一个非保税仓，各放一条质量类库存。
        var bondedWh = await db.Warehouses.FirstOrDefaultAsync(x => x.CustomsRegime == "1210")
            ?? await db.Warehouses.FirstAsync();
        var normalWh = await db.Warehouses.FirstAsync(x => x.CustomsRegime != "1210");

        var invBonded = new WmsInventory
        {
            WarehouseId = bondedWh.WarehouseId, ProductName = $"回填保税-{Guid.NewGuid():N}",
            StockType = StockTypes.Defect, Quantity = 1, UpdatedAt = DateTime.UtcNow,
        };
        var invNormal = new WmsInventory
        {
            WarehouseId = normalWh.WarehouseId, ProductName = $"回填普通-{Guid.NewGuid():N}",
            StockType = StockTypes.Inspect, Quantity = 1, UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.AddRange(invBonded, invNormal);
        await db.SaveChangesAsync();

        // 模拟真实存量库：raw SQL 同时写入物理 StockType 兼容列并清空双维度。
        // 3.4 后 StockType 是计算属性、setter 不再写物理列，故此处显式 SQL 造存量数据，
        // 验证 3.1 的 BackfillStockDimensions 对历史库仍有价值。
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE wms_inventory SET StockType='defect', StockStatus='', CustomsStatus='' WHERE InventoryId={0}",
            invBonded.InventoryId);
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE wms_inventory SET StockType='inspect', StockStatus='', CustomsStatus='' WHERE InventoryId={0}",
            invNormal.InventoryId);

        db.ChangeTracker.Clear();
        WmsDbSeeder.BackfillStockDimensions(db);

        db.ChangeTracker.Clear();
        var b = await db.Inventories.AsNoTracking().FirstAsync(x => x.InventoryId == invBonded.InventoryId);
        var n = await db.Inventories.AsNoTracking().FirstAsync(x => x.InventoryId == invNormal.InventoryId);
        b.StockStatus.Should().Be(StockStatuses.Defect);
        b.CustomsStatus.Should().Be(bondedWh.CustomsRegime == "1210" ? CustomsStatuses.Bonded : CustomsStatuses.None);
        n.StockStatus.Should().Be(StockStatuses.Inspect);
        n.CustomsStatus.Should().Be(CustomsStatuses.None);

        // 幂等：再回填一次，不报错、不改值。
        WmsDbSeeder.BackfillStockDimensions(db);
        db.ChangeTracker.Clear();
        var b2 = await db.Inventories.AsNoTracking().FirstAsync(x => x.InventoryId == invBonded.InventoryId);
        b2.CustomsStatus.Should().Be(b.CustomsStatus);
    }

    [Fact]
    public async Task ReviewEndpoint_ReturnsInferredBondedQualityStock()
    {
        using var db = NewDb();
        var bondedWh = await db.Warehouses.FirstOrDefaultAsync(x => x.CustomsRegime == "1210")
            ?? await db.Warehouses.FirstAsync();
        var inv = new WmsInventory
        {
            WarehouseId = bondedWh.WarehouseId, ProductName = $"复核清单-{Guid.NewGuid():N}",
            StockType = StockTypes.Return, Quantity = 1, UpdatedAt = DateTime.UtcNow,
            StockStatus = StockStatuses.Return, CustomsStatus = CustomsStatuses.Bonded,
        };
        db.Inventories.Add(inv);
        await db.SaveChangesAsync();
        var productName = inv.ProductName;
        // 新增时派生按无 regime 口径给 none；模拟 D3 回填按保税仓推断为 bonded 后才进复核清单。
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE wms_inventory SET CustomsStatus='bonded' WHERE InventoryId={0}", inv.InventoryId);
        db.ChangeTracker.Clear();

        var resp = await _client.GetAsync("/api/inventory/stock-dimension-review");
        var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data").EnumerateArray().ToList();
        data.Should().Contain(x => x.GetProperty("productName").GetString() == productName,
            "被推断为 bonded 的质量类库存应出现在复核清单");
    }
}
