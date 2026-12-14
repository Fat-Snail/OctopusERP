using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 阶段 3.2：库存视图/台账读取点迁到双维度口径的迁移验证。
///
/// 手法沿用阶段 2：raw SQL 制造「双维度列 ≠ StockType 派生值」的不一致状态，
/// 断言读取点采用双维度列（已回填的权威值），而不是回退到 StockType。
/// 同时覆盖未回填时整对回退、兼容筛选与台账派生。
/// </summary>
public class StockDimensionReadMigrationTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public StockDimensionReadMigrationTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private WmsDbContext NewDb() => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<WmsDbContext>();

    /// <summary>造一条库存并直接写权威双维度 (inspect, bonded)——这是单值 StockType 无法表达的组合
    /// （保税待检）。阶段 3.4：StockType 是双维度的计算视图，由 (inspect,bonded) 回推为 inspect，
    /// 不再有"单值与双维度不一致"的过渡状态。这里用 raw SQL 绕过 setter 直接落双维度，
    /// 验证读取点以双维度为唯一权威。</summary>
    private async Task<long> CreateInconsistentInventoryAsync(string productName)
    {
        using var db = NewDb();
        var wh = await db.Warehouses.FirstAsync();
        var inv = new WmsInventory
        {
            WarehouseId = wh.WarehouseId, ProductName = productName,
            StockStatus = StockStatuses.Inspect, CustomsStatus = CustomsStatuses.Bonded,
            StockDimensionsPinned = true, Quantity = 5, UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.Add(inv);
        await db.SaveChangesAsync();
        return inv.InventoryId;
    }

    [Fact]
    public async Task InventoryList_UsesDualDimensionColumns_NotStockType()
    {
        var name = $"迁移验证-列表-{Guid.NewGuid():N}";
        await CreateInconsistentInventoryAsync(name);

        var doc = await (await _client.GetAsync($"/api/inventory?keyword={Uri.EscapeDataString(name)}"))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        var rows = doc!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        var row = rows.Single(x => x.GetProperty("productName").GetString() == name);

        // 阶段 3.4：stockType 是双维度的兼容计算视图，(inspect,bonded) 回推为 inspect。
        row.GetProperty("stockType").GetString().Should().Be(StockStatuses.Inspect, "兼容列由权威双维度回推");
        row.GetProperty("stockStatus").GetString().Should().Be(StockStatuses.Inspect, "读取点应取已回填的质量维度");
        row.GetProperty("customsStatus").GetString().Should().Be(CustomsStatuses.Bonded, "读取点应取已回填的监管维度");
    }

    [Fact]
    public async Task LowStock_UsesDualDimensionColumns()
    {
        var name = $"迁移验证-低库存-{Guid.NewGuid():N}";
        using (var db = NewDb())
        {
            var wh = await db.Warehouses.FirstAsync();
            var inv = new WmsInventory
            {
                WarehouseId = wh.WarehouseId, ProductName = name,
                StockType = StockTypes.Defect, Quantity = 0, SafetyStock = 100,
                UpdatedAt = DateTime.UtcNow,
            };
            db.Inventories.Add(inv);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE wms_inventory SET StockStatus='inspect', CustomsStatus='bonded' WHERE InventoryId={0}",
                inv.InventoryId);
        }

        var doc = await (await _client.GetAsync("/api/inventory/low-stock"))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        var rows = doc!.RootElement.GetProperty("data").EnumerateArray().ToList();
        var row = rows.Single(x => x.GetProperty("productName").GetString() == name);
        row.GetProperty("stockStatus").GetString().Should().Be(StockStatuses.Inspect);
        row.GetProperty("customsStatus").GetString().Should().Be(CustomsStatuses.Bonded);
    }

    [Fact]
    public async Task CrossBorderView_UsesDualDimensionColumns()
    {
        var name = $"迁移验证-跨境-{Guid.NewGuid():N}";
        await CreateInconsistentInventoryAsync(name);

        var doc = await (await _client.GetAsync($"/api/inventory/cross-border-view?keyword={Uri.EscapeDataString(name)}"))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        var rows = doc!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        // 阶段 3.4：跨境行按仓+货主+维度分组（无 productName），按权威双维度定位。
        var row = rows.Single(x => x.GetProperty("stockStatus").GetString() == StockStatuses.Inspect
            && x.GetProperty("customsStatus").GetString() == CustomsStatuses.Bonded);
        row.GetProperty("stockType").GetString().Should().Be(StockStatuses.Inspect, "兼容列由双维度回推");
    }

    [Fact]
    public async Task ProductDetail_UsesDualDimensionColumns()
    {
        var name = $"迁移验证-详情-{Guid.NewGuid():N}";
        using var db = NewDb();
        var wh = await db.Warehouses.FirstAsync();
        var plmId = 88770001L;
        var inv = new WmsInventory
        {
            WarehouseId = wh.WarehouseId, PlmProductId = plmId, ProductName = name,
            StockType = StockTypes.Defect, Quantity = 3, UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.Add(inv);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE wms_inventory SET StockStatus='inspect', CustomsStatus='bonded' WHERE InventoryId={0}",
            inv.InventoryId);

        var svc = _factory.Services.CreateScope().ServiceProvider.GetRequiredService<InventoryService>();
        var details = await svc.GetDetailsByProductAsync(plmId);
        var row = details.Single(x => x.WarehouseId == wh.WarehouseId);
        row.StockStatus.Should().Be(StockStatuses.Inspect);
        row.CustomsStatus.Should().Be(CustomsStatuses.Bonded);
    }

    [Fact]
    public async Task Reader_FallsBackToStockType_WhenColumnsMissing()
    {
        // 未回填（空列）必须整对回退，不能出现「一半派生一半兜底」。
        var (quality, customs) = StockDimensionReader.Read(StockTypes.Defect, "", "");
        quality.Should().Be(StockStatuses.Defect);
        customs.Should().Be(CustomsStatuses.None);

        // 单列缺失同样整对回退（不能用已填的那一列 + 另一列兜底值拼凑）。
        var (q2, c2) = StockDimensionReader.Read(StockTypes.Bonded, "defect", "");
        q2.Should().Be(StockStatuses.Available);
        c2.Should().Be(CustomsStatuses.Bonded);
    }

    [Fact]
    public async Task NewDimensionFilters_WorkAlongsideLegacyStockType()
    {
        // 已回填为 (inspect,bonded) 的行：新维度筛选应命中，旧 stockType=defect 也应命中（写入兼容）。
        var name = $"迁移验证-筛选-{Guid.NewGuid():N}";
        await CreateInconsistentInventoryAsync(name);

        var byQuality = await (await _client.GetAsync(
            $"/api/inventory?keyword={Uri.EscapeDataString(name)}&stockStatus=inspect"))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        byQuality!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray()
            .Should().Contain(x => x.GetProperty("productName").GetString() == name);

        var byCustoms = await (await _client.GetAsync(
            $"/api/inventory?keyword={Uri.EscapeDataString(name)}&customsStatus=bonded"))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        byCustoms!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray()
            .Should().Contain(x => x.GetProperty("productName").GetString() == name);

        // 阶段 3.4：旧 stockType 参数单值派生为双维度后过滤——(inspect,bonded) 的行
        // 其兼容 stockType 视图为 inspect，故 stockType=inspect 命中；defect 不再命中。
        var legacy = await (await _client.GetAsync(
            $"/api/inventory?keyword={Uri.EscapeDataString(name)}&stockType=inspect"))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        legacy!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray()
            .Should().Contain(x => x.GetProperty("productName").GetString() == name);

        var wrongLegacy = await (await _client.GetAsync(
            $"/api/inventory?keyword={Uri.EscapeDataString(name)}&stockType=defect"))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        wrongLegacy!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray()
            .Should().NotContain(x => x.GetProperty("productName").GetString() == name);
    }

    [Fact]
    public async Task Ledger_DerivesDimensionsFromStockTypeAndRegime()
    {
        using var db = NewDb();
        // 台账的监管维度来自记录上的 CustomsRegime（D3 口径），质量维度来自 StockType。
        var ledger = new WmsBondedLedger
        {
            WarehouseId = 999, InventoryId = 0, ProductName = "台账迁移验证",
            StockType = StockTypes.Inspect, CustomsRegime = "1210",
            ChangeType = "in", Quantity = 1, CreatedAt = DateTime.UtcNow,
        };
        ledger.StockStatus.Should().Be(StockStatuses.Inspect);
        ledger.CustomsStatus.Should().Be(CustomsStatuses.Bonded, "1210 保税监管方式应推断为 bonded");

        var normal = new WmsBondedLedger
        {
            WarehouseId = 999, InventoryId = 0, ProductName = "台账迁移验证-普通",
            StockType = StockTypes.Defect, CustomsRegime = "9610",
            ChangeType = "in", Quantity = 1, CreatedAt = DateTime.UtcNow,
        };
        normal.StockStatus.Should().Be(StockStatuses.Defect);
        normal.CustomsStatus.Should().Be(CustomsStatuses.None);
    }

    [Fact]
    public void LegacyFilter_MatchesByDerivedSingleValue()
    {
        // 兼容筛选：回推单值比较，保证过渡期 bonded/defect 等筛选语义不变。
        StockDimensionReader.MatchesLegacyFilter("bonded", StockStatuses.Available, CustomsStatuses.Bonded).Should().BeTrue();
        StockDimensionReader.MatchesLegacyFilter("defect", StockStatuses.Defect, CustomsStatuses.Bonded).Should().BeTrue();
        StockDimensionReader.MatchesLegacyFilter("duty_paid", StockStatuses.Available, CustomsStatuses.DutyPaid).Should().BeTrue();
        StockDimensionReader.MatchesLegacyFilter("bonded", StockStatuses.Available, CustomsStatuses.DutyPaid).Should().BeFalse();
        StockDimensionReader.MatchesLegacyFilter("unknown", StockStatuses.Inspect, CustomsStatuses.None).Should().BeFalse();
    }
}
