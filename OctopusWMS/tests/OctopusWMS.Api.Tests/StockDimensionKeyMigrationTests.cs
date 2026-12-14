using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 阶段 3.3：复合分账键切换验证。
///
/// 分账键从单值 StockType 切到 (StockStatus, CustomsStatus) 复合键：
/// - FindAsync 内部按仓库 CustomsRegime 派生期望双维度，调用方仍传单值（零改动）；
/// - FindByDimensionsAsync 精确定位单值无法表达的组合（in_production、inspect/duty_paid 等）；
/// - 未回填存量行回退按 StockType 命中，过渡期不漏账；
/// - SaveChanges 派生尊重显式权威双维度，StockType 变更仍重派生（3.1 契约不变）。
/// </summary>
public class StockDimensionKeyMigrationTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;

    public StockDimensionKeyMigrationTests(WmsTestFactory factory) => _factory = factory;

    private IServiceScope NewScope() => _factory.Services.CreateScope();
    private static string Unique(string p) => $"KEY-{p}-{Guid.NewGuid():N}"[..30];

    [Fact]
    public async Task FindAsync_SameProductDifferentSingleValues_AreSeparateAccounts()
    {
        // 同仓同商品，bonded 与 duty_paid 单值应定位到两条独立库存（复合键核心：不串账）。
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<StockLedgerService>();
        var name = Unique("BondVsDuty");

        var bonded = await ledger.FindAsync(5, null, name, StockTypes.Bonded, createIfMissing: true);
        var dutyPaid = await ledger.FindAsync(5, null, name, StockTypes.DutyPaid, createIfMissing: true);
        await db.SaveChangesAsync();

        bonded.Should().NotBeNull();
        dutyPaid.Should().NotBeNull();
        bonded!.InventoryId.Should().NotBe(dutyPaid!.InventoryId);
        bonded.StockStatus.Should().Be(StockStatuses.Available);
        bonded.CustomsStatus.Should().Be(CustomsStatuses.Bonded);
        dutyPaid.CustomsStatus.Should().Be(CustomsStatuses.DutyPaid);

        // 再定位一次应命中各自记录，不新建第三条
        var bondedAgain = await ledger.FindAsync(5, null, name, StockTypes.Bonded);
        bondedAgain!.InventoryId.Should().Be(bonded.InventoryId);
    }

    [Fact]
    public async Task FindByDimensionsAsync_DistinguishesSameQualityDifferentCustoms()
    {
        // 单值 StockType 无法区分 (inspect,duty_paid) 与 (inspect,bonded)——两者回推单值都是 inspect。
        // 复合键入口必须把它们定位为两条独立库存。
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<StockLedgerService>();
        var name = Unique("InspectCustoms");

        var inspectedDuty = await ledger.FindByDimensionsAsync(5, null, name,
            StockStatuses.Inspect, CustomsStatuses.DutyPaid, createIfMissing: true);
        var inspectedBonded = await ledger.FindByDimensionsAsync(5, null, name,
            StockStatuses.Inspect, CustomsStatuses.Bonded, createIfMissing: true);
        await db.SaveChangesAsync();

        inspectedDuty!.InventoryId.Should().NotBe(inspectedBonded!.InventoryId);
        inspectedDuty.StockStatus.Should().Be(StockStatuses.Inspect);
        inspectedDuty.CustomsStatus.Should().Be(CustomsStatuses.DutyPaid);
        inspectedBonded.CustomsStatus.Should().Be(CustomsStatuses.Bonded);

        // 精确定位各自命中
        (await ledger.FindByDimensionsAsync(5, null, name, StockStatuses.Inspect, CustomsStatuses.DutyPaid))!
            .InventoryId.Should().Be(inspectedDuty.InventoryId);
        (await ledger.FindByDimensionsAsync(5, null, name, StockStatuses.Inspect, CustomsStatuses.Bonded))!
            .InventoryId.Should().Be(inspectedBonded.InventoryId);
    }

    [Fact]
    public async Task FindByDimensionsAsync_InProduction_IsNotOverwrittenByDerivation()
    {
        // in_production 无单值对应：ToStockType 回推为 in_production（非法单值），
        // 派生若从 StockType 重算会冲成 (available,none)。pinned 标记必须保护显式双维度。
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<StockLedgerService>();
        var name = Unique("InProduction");

        var inv = await ledger.FindByDimensionsAsync(1, null, name,
            StockStatuses.InProduction, CustomsStatuses.None, createIfMissing: true);
        await db.SaveChangesAsync();

        inv!.StockStatus.Should().Be(StockStatuses.InProduction);
        inv.CustomsStatus.Should().Be(CustomsStatuses.None);

        db.ChangeTracker.Clear();
        var reloaded = await db.Inventories.FirstAsync(x => x.InventoryId == inv.InventoryId);
        reloaded.StockStatus.Should().Be(StockStatuses.InProduction, "显式权威双维度不得被 SaveChanges 派生覆盖");
    }

    [Fact]
    public async Task FindAsync_UnbackfilledLegacyRow_FallsBackToStockType()
    {
        // 未回填存量行（双维度列为空）必须回退按 StockType 命中，避免过渡期漏账。
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<StockLedgerService>();
        var name = Unique("Unbackfill");

        var inv = new WmsInventory
        {
            WarehouseId = 1, ProductName = name, StockType = StockTypes.Defect,
            StockStatus = "", CustomsStatus = "", Quantity = 3, UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.Add(inv);
        await db.SaveChangesAsync();
        // raw SQL 清空双维度列，模拟未回填存量（绕过派生）
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE wms_inventory SET StockStatus='', CustomsStatus='' WHERE InventoryId={0}", inv.InventoryId);
        db.ChangeTracker.Clear();

        var found = await ledger.FindAsync(1, null, name, StockTypes.Defect);
        found.Should().NotBeNull();
        found!.InventoryId.Should().Be(inv.InventoryId, "未回填行应回退按 StockType 命中");
    }

    [Fact]
    public async Task FindAsync_QualityStock_DerivesByWarehouseRegime()
    {
        // D3 一致性：同样的 inspect 单值，保税仓派生 bonded，普通仓派生 none。
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<StockLedgerService>();
        var bondName = Unique("BondInspect");
        var normName = Unique("NormInspect");

        var bonded = await ledger.FindAsync(5, null, bondName, StockTypes.Inspect, createIfMissing: true);
        var normal = await ledger.FindAsync(1, null, normName, StockTypes.Inspect, createIfMissing: true);
        await db.SaveChangesAsync();

        bonded!.CustomsStatus.Should().Be(CustomsStatuses.Bonded, "1210 保税仓的质量类库存应派生 bonded");
        normal!.CustomsStatus.Should().Be(CustomsStatuses.None, "普通仓质量类库存应派生 none");
    }

    [Fact]
    public void AssertType_UsesDualDimensions()
    {
        // 保税仓质量类库存 (defect,bonded)：质量类单值 defect 推断 customs=none，
        // 按兼容规则（none 不强制监管维度）应视为匹配；duty_paid 单值应视为不匹配。
        var inv = new WmsInventory
        {
            WarehouseId = 5, ProductName = "assert", StockType = StockTypes.Defect,
            StockStatus = StockStatuses.Defect, CustomsStatus = CustomsStatuses.Bonded,
        };

        StockLedgerService.AssertType(inv, StockTypes.Defect).Should().BeNull("质量类单值按质量维度匹配");
        StockLedgerService.AssertType(inv, StockTypes.DutyPaid).Should().NotBeNull("不同质量维度应拦截");
    }

    [Fact]
    public async Task AdjustAsync_AcceptsInProductionDimension()
    {
        // AdjustAsync 改以双维度校验，in_production 等无单值对应的组合应可正常增减。
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<StockLedgerService>();
        var name = Unique("AdjustProd");

        var inv = await ledger.FindByDimensionsAsync(1, null, name,
            StockStatuses.InProduction, CustomsStatuses.None, createIfMissing: true);
        var (balance, error) = await ledger.AdjustAsync(inv!, 10, "TEST", name);
        await db.SaveChangesAsync();

        error.Should().BeNull();
        balance.Should().Be(10);
        inv!.Quantity.Should().Be(10);
    }

    [Fact]
    public async Task QueryAsync_FiltersByDualDimensions()
    {
        // 台账查询新增双维度筛选：保税仓缺陷品按 (defect,bonded) 过滤。
        using var scope = NewScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<StockLedgerService>();
        var name = Unique("LedgerFilter");

        var bonded = await ledger.FindByDimensionsAsync(5, null, name,
            StockStatuses.Defect, CustomsStatuses.Bonded, createIfMissing: true);
        await ledger.AdjustAsync(bonded!, 5, "TEST", name);
        await db.SaveChangesAsync();

        var byQuality = await ledger.QueryAsync(warehouseId: 5, stockType: null, plmProductId: null,
            refNo: name, take: 200, stockStatus: StockStatuses.Defect);
        byQuality.Should().ContainSingle(x => x.RefNo == name);

        var byCustoms = await ledger.QueryAsync(warehouseId: 5, stockType: null, plmProductId: null,
            refNo: name, take: 200, customsStatus: CustomsStatuses.Bonded);
        byCustoms.Should().ContainSingle(x => x.RefNo == name);

        var wrongCustoms = await ledger.QueryAsync(warehouseId: 5, stockType: null, plmProductId: null,
            refNo: name, take: 200, customsStatus: CustomsStatuses.None);
        wrongCustoms.Should().NotContain(x => x.RefNo == name);
    }
}
