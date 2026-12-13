using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// FIX-09 头程在途库存属性：头程单 StockType 为权威来源，不再靠关联 ASN 反推，
/// 未指定时归 unknown 而非默认 duty_paid。含存量库列级自愈。
/// </summary>
public class HeadwayStockTypeTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public HeadwayStockTypeTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static async Task<(int Code, JsonElement Data, string Msg)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"),
            doc.RootElement.GetProperty("msg").GetString() ?? "");
    }

    private async Task<JsonElement> ViewAsync(string url)
    {
        var (code, data, msg) = await Read(await _client.GetAsync(url));
        code.Should().Be(200, msg);
        return data;
    }

    /// <summary>读取某仓某库存属性的在途数量（无对应行返回 0），用于基线差值断言。</summary>
    private async Task<decimal> InTransitOfAsync(long warehouseId, string stockType)
    {
        var rows = (await ViewAsync("/api/inventory/cross-border-view")).GetProperty("rows").EnumerateArray();
        foreach (var row in rows)
            if (row.GetProperty("warehouseId").GetInt64() == warehouseId
                && row.GetProperty("stockType").GetString() == stockType)
                return row.GetProperty("inTransitQty").GetDecimal();
        return 0m;
    }

    private static long CreateInTransitHeadway(WmsDbContext db, string no, string stockType, long destWarehouseId, decimal qty)
    {
        var h = new WmsHeadwayShipment
        {
            ShipmentNo = no, TransportMode = "sea", StockType = stockType,
            OriginWarehouseId = 1, DestinationWarehouseId = destWarehouseId,
            Status = "in_transit", CreatedAt = DateTime.UtcNow,
            Items = new List<WmsHeadwayItem>
            {
                new() { PlmProductId = DemoPlmCatalog.Dress.ProductId, ProductName = DemoPlmCatalog.Dress.ProductName, Quantity = qty, PackageCount = 1 },
            },
        };
        db.HeadwayShipments.Add(h);
        db.SaveChanges();
        return h.ShipmentId;
    }

    [Fact]
    public void StockTypes_NormalizeForHeadway()
    {
        StockTypes.NormalizeForHeadway(null).Should().Be(StockTypes.Unknown);
        StockTypes.NormalizeForHeadway("  ").Should().Be(StockTypes.Unknown);
        StockTypes.NormalizeForHeadway(" BONDED ").Should().Be("bonded");
        // 普通 Normalize 仍保持原行为（空 → duty_paid），不影响其它模块
        StockTypes.Normalize(null).Should().Be(StockTypes.DutyPaid);
    }

    [Fact]
    public async Task SeedHeadways_CarryAuthoritativeStockType()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.HeadwayShipments.Single(x => x.ShipmentNo == "HW-DEMO-0001").StockType.Should().Be("duty_paid");
        db.HeadwayShipments.Single(x => x.ShipmentNo == "HW-DEMO-0002").StockType.Should().Be("bonded");
        db.HeadwayShipments.Single(x => x.ShipmentNo == "HW-DEMO-0003").StockType.Should().Be("bonded");
    }

    [Fact]
    public async Task InTransit_BondedHeadway_LandsInBondedNotDutyPaid()
    {
        // FIX-09 核心：保税头程在途归属 bonded，即使没有 ASN 也不误标为 duty_paid。
        var beforeBonded = await InTransitOfAsync(4, "bonded");
        var beforeDutyPaid = await InTransitOfAsync(4, "duty_paid");
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            CreateInTransitHeadway(db, $"HW-TEST-BOND-{Guid.NewGuid():N}"[..22], "bonded", 4, 42m);
        }

        (await InTransitOfAsync(4, "bonded")).Should().Be(beforeBonded + 42m);
        // 原 duty_paid 在途不受影响（不再按仓默认归属）
        (await InTransitOfAsync(4, "duty_paid")).Should().Be(beforeDutyPaid);
        var rows = (await ViewAsync("/api/inventory/cross-border-view")).GetProperty("rows").EnumerateArray().ToList();
        var bonded = rows.Single(x => x.GetProperty("warehouseId").GetInt64() == 4
                                   && x.GetProperty("stockType").GetString() == "bonded");
        bonded.GetProperty("availableQty").GetDecimal().Should().Be(0m, "在途不进可售");
    }

    [Fact]
    public async Task InTransit_UnspecifiedHeadway_LandsInUnknown_NotDutyPaid()
    {
        // FIX-09：头程单未指定库存属性时归 unknown，绝不默认完税。
        var beforeUnknown = await InTransitOfAsync(4, "unknown");
        var beforeDutyPaid = await InTransitOfAsync(4, "duty_paid");
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            CreateInTransitHeadway(db, $"HW-TEST-UNK-{Guid.NewGuid():N}"[..22], StockTypes.Unknown, 4, 17m);
        }

        (await InTransitOfAsync(4, "unknown")).Should().Be(beforeUnknown + 17m);
        (await InTransitOfAsync(4, "duty_paid")).Should().Be(beforeDutyPaid, "未指定头程不得混入完税在途");
    }

    [Fact]
    public async Task InTransit_AsnStockType_DoesNotOverrideHeadway()
    {
        // "ASN 仅作校验"：头程单 bonded + 关联 ASN 说 duty_paid，在途仍按头程 bonded 归属。
        var beforeBonded = await InTransitOfAsync(4, "bonded");
        var beforeDutyPaid = await InTransitOfAsync(4, "duty_paid");
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var shipmentId = CreateInTransitHeadway(db, $"HW-TEST-ASN-{Guid.NewGuid():N}"[..22], "bonded", 4, 9m);
            db.Asns.Add(new WmsAsn
            {
                AsnNo = $"ASN-TEST-{Guid.NewGuid():N}"[..20], HeadwayShipmentId = shipmentId,
                WarehouseId = 4, StockType = "duty_paid", Status = "scheduled",
                ExpectedArrivalAt = DateTime.UtcNow.AddDays(1), CreatedAt = DateTime.UtcNow,
                Items = new List<WmsAsnItem>(),
            });
            db.SaveChanges();
        }

        (await InTransitOfAsync(4, "bonded")).Should().Be(beforeBonded + 9m, "按头程单 bonded 归属，不受 ASN 影响");
        (await InTransitOfAsync(4, "duty_paid")).Should().Be(beforeDutyPaid, "ASN 的 duty_paid 不得反推覆盖头程");
    }

    [Fact]
    public async Task CreateHeadway_NormalizesStockType()
    {
        var payload = new
        {
            transportMode = "sea", incoterm = "DDP", stockType = " BONDED ",
            originWarehouseId = 1L, destinationWarehouseId = 4L,
            packageCount = 1, grossWeight = 1m, items = Array.Empty<object>(),
        };
        var (code, data, msg) = await Read(await _client.PostAsJsonAsync("/api/headway", payload));
        code.Should().Be(200, msg);
        data.GetProperty("stockType").GetString().Should().Be("bonded");

        // 非法值归 unknown
        var badPayload = new
        {
            transportMode = "sea", stockType = "FOB",
            originWarehouseId = 1L, destinationWarehouseId = 4L,
            packageCount = 1, grossWeight = 1m, items = Array.Empty<object>(),
        };
        var (code2, data2, msg2) = await Read(await _client.PostAsJsonAsync("/api/headway", badPayload));
        code2.Should().Be(200, msg2);
        data2.GetProperty("stockType").GetString().Should().Be(StockTypes.Unknown);
    }

    [Fact]
    public void SeedSchema_LegacyDbGetsStockTypeColumn()
    {
        var conn = new SqliteConnection($"Data Source=headway_stock_legacy_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        try
        {
            var options = new DbContextOptionsBuilder<WmsDbContext>().UseSqlite(conn).Options;
            using var db = new WmsDbContext(options);
            db.Database.EnsureCreated();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "ALTER TABLE wms_headway_shipment DROP COLUMN StockType";
                cmd.ExecuteNonQuery();
            }
            WmsDbSeeder.Seed(db);

            using var check = conn.CreateCommand();
            check.CommandText = "SELECT sql FROM sqlite_master WHERE type='table' AND name='wms_headway_shipment'";
            (check.ExecuteScalar() as string)!.Should().Contain("DEFAULT 'unknown'");
            check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('wms_headway_shipment') WHERE name='StockType'";
            Convert.ToInt32(check.ExecuteScalar()).Should().Be(1);
        }
        finally
        {
            conn.Close();
        }
    }

    // ─── FIX-09 续：InventoryService 商品明细的在途口径必须与跨境总览一致 ───

    /// <summary>直接调用服务层（该接口对外有 HMAC 签名保护，不走 HTTP）。</summary>
    private async Task<List<ProductStockDetail>> DetailsAsync(long plmProductId)
    {
        using var scope = _factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<InventoryService>();
        return await svc.GetDetailsByProductAsync(plmProductId);
    }

    private static decimal InTransitOf(List<ProductStockDetail> rows, long warehouseId, string stockType) =>
        rows.Where(x => x.WarehouseId == warehouseId && x.StockType == stockType)
            .Select(x => x.InTransitQty).FirstOrDefault();

    [Fact]
    public async Task InventoryDetails_BondedHeadway_LandsInBondedNotDutyPaid()
    {
        // 修复前 InventoryService 硬编码 duty_paid，保税头程在途会被错标为完税。
        // 用基线差值断言，避免与同类其它用例共享库互相污染。
        var before = InTransitOf(await DetailsAsync(DemoPlmCatalog.Dress.ProductId), 4, "bonded");
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            CreateInTransitHeadway(db, $"HW-INV-BOND-{Guid.NewGuid():N}"[..22], "bonded", 4, 33m);
        }

        var rows = await DetailsAsync(DemoPlmCatalog.Dress.ProductId);
        InTransitOf(rows, 4, "bonded").Should().Be(before + 33m, "保税头程在途应归 bonded");
    }

    [Fact]
    public async Task InventoryDetails_UnspecifiedHeadway_LandsInUnknown()
    {
        // 未声明属性的头程必须归 unknown，不得默认完税。
        var before = InTransitOf(await DetailsAsync(DemoPlmCatalog.Dress.ProductId), 4, StockTypes.Unknown);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            CreateInTransitHeadway(db, $"HW-INV-UNK-{Guid.NewGuid():N}"[..22], StockTypes.Unknown, 4, 21m);
        }

        var rows = await DetailsAsync(DemoPlmCatalog.Dress.ProductId);
        InTransitOf(rows, 4, StockTypes.Unknown).Should().Be(before + 21m, "未声明头程应归 unknown");
    }

    [Fact]
    public async Task InventoryDetails_AndCrossBorderView_AgreeOnStockType()
    {
        // 同一批头程在两个视图里的归属必须一致——这正是修复前的双口径缺陷。
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            CreateInTransitHeadway(db, $"HW-INV-SAME-{Guid.NewGuid():N}"[..22], "bonded", 4, 7m);
        }

        var rows = await DetailsAsync(DemoPlmCatalog.Dress.ProductId);
        var fromDetails = InTransitOf(rows, 4, "bonded");
        var fromView = await InTransitOfAsync(4, "bonded");

        fromDetails.Should().Be(fromView, "商品明细与跨境总览必须同口径");
    }

    [Fact]
    public void StockTypes_NormalizeForHeadway_RejectsInvalidValues()
    {
        // 权威口径：非法值与空值一律归 unknown，不能落成脏属性。
        StockTypes.NormalizeForHeadway(null).Should().Be(StockTypes.Unknown);
        StockTypes.NormalizeForHeadway("  ").Should().Be(StockTypes.Unknown);
        StockTypes.NormalizeForHeadway("fob").Should().Be(StockTypes.Unknown, "非法属性不得直接落库");
        StockTypes.NormalizeForHeadway(" BONDED ").Should().Be("bonded");
        // 普通 Normalize 行为不变，避免影响其它模块
        StockTypes.Normalize(null).Should().Be(StockTypes.DutyPaid);
    }
}
