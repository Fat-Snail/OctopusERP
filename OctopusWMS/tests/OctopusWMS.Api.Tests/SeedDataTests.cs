using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// CB-DEMO：验证每个栏目都有可演示案例数据，且补种幂等、存量库可补种。
/// 对应规则 .claude/rules/seed-data.md。
/// </summary>
public class SeedDataTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public SeedDataTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    public static TheoryData<string> ListEndpoints => new()
    {
        "/api/warehouse",          // 仓库管理
        "/api/inventory",          // 库存查询
        "/api/inbound",            // 入库管理
        "/api/outbound",           // 出库管理
        "/api/stocktake",          // 盘点管理
        "/api/customs-products",   // 商品跨境档案
        "/api/sku-mappings",       // 平台 SKU 映射
        "/api/headway",            // 头程运输单
        "/api/asn",                // ASN 预约到货
        "/api/stock-ledger",       // 库存流水账
        "/api/inventory/cross-border-view", // 跨境库存总览
        "/api/shipping-labels",    // 国际面单
        "/api/tracking/alerts",    // 轨迹异常告警
        "/api/currency/rates",     // 多币种汇率
        "/api/currency/amounts",   // 双金额台账
        "/api/packing/lists",      // 装箱单
        "/api/packing/bills",      // 提单
        "/api/serials",            // 序列号追溯
        "/api/serials/orders",     // 贴标换标作业
        "/api/customs-documents",  // 报关报检单据
        "/api/tax/rates",          // 关税税率表
        "/api/compliance/rules",   // 禁限运规则
        "/api/customs-clearance",  // 清关单
        "/api/customs-clearance/exceptions", // 清关异常单
    };

    [Theory]
    [MemberData(nameof(ListEndpoints))]
    public async Task EveryListView_HasDemoRows(string url)
    {
        var doc = await (await _client.GetAsync(url)).Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");

        // 列表统一返回 { rows, total }；cross-border-view 亦如此。
        var rows = data.GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty($"{url} 应有可演示案例数据");
    }

    [Fact]
    public void Seed_Again_IsIdempotent_ForDemoData()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();

        var before = DemoCounts(db);

        WmsDbSeeder.Seed(db);

        DemoCounts(db).Should().BeEquivalentTo(before);
    }

    private static Dictionary<string, int> DemoCounts(WmsDbContext db)
    {
        var skus = DemoPlmCatalog.All.Select(p => p.SkuCode).ToList();
        var plmIds = DemoPlmCatalog.All.Select(p => p.ProductId).ToList();
        return new()
        {
            ["warehouse"] = db.Warehouses.Count(x => x.WarehouseCode == "WH-DE01" || x.WarehouseCode == "WH-CN-NINGBO"),
            ["inventory"] = db.Inventories.Count(x => x.ProductCode != null && skus.Contains(x.ProductCode)),
            ["customs"] = db.CustomsProducts.Count(x => plmIds.Contains(x.PlmProductId)),
            ["mapping"] = db.SkuMappings.Count(x => skus.Contains(x.Sku)),
            ["headway"] = db.HeadwayShipments.Count(x => x.ShipmentNo == "HW-DEMO-0003"),
            ["asn"] = db.Asns.Count(x => x.AsnNo == "ASN-DEMO-0003" || x.AsnNo == "ASN-DEMO-0004"),
            ["diff"] = db.ReceivingDiffs.Count(x => x.Reason == "承运商装卸短装（演示）"),
            ["ledger"] = db.BondedLedgers.Count(x => x.RefNo.Contains("DEMO-")),
            ["label"] = db.ShippingLabels.Count(x => x.LabelNo == "LBL-DEMO-0001"),
            ["track_event"] = db.TrackingEvents.Count(x => x.TrackingNo == "SIM-DEMO-TRACK-0001"),
            ["track_alert"] = db.TrackingAlerts.Count(x => x.TrackingNo == "SIM-DEMO-TRACK-0001"),
            ["fx_rate"] = db.ExchangeRates.Count(x => x.Source == "SIM-FX（演示）"),
            ["currency_amount"] = db.CurrencyAmounts.Count(x => x.RefNo == "OUT-DEMO-CB04"),
            ["packing"] = db.PackingLists.Count(x => x.PackingListNo == "PL-DEMO-0001"),
            ["bill"] = db.BillOfLadings.Count(x => x.BlNo == "MBL-DEMO-0001"),
            ["serial"] = db.SerialNumbers.Count(x => x.SerialNo.StartsWith("SN-DEMO-")),
            ["label_order"] = db.LabelingOrders.Count(x => x.LabelOrderNo == "LB-DEMO-0001"),
            ["customs_doc"] = db.CustomsDocuments.Count(x => x.DocNo.EndsWith("-DEMO-0001")),
            ["tax_rate"] = db.TaxRates.Count(x => x.Remark == "演示税率"),
            ["compliance_rule"] = db.ComplianceRules.Count(x => x.Message.EndsWith("（演示规则）")),
            ["clearance"] = db.Clearances.Count(x => x.ClearanceNo == "CLR-DEMO-0001"),
            ["clearance_ex"] = db.ClearanceExceptions.Count(x => x.Severity == "critical"),
        };
    }

    [Fact]
    public void Seed_OnExistingDb_StillAddsDemoData()
    {
        // 模拟存量库：已有 SyncUsers（会跳过基础种子），但演示表为空。
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source=seed_existing_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        var options = new DbContextOptionsBuilder<WmsDbContext>().UseSqlite(conn).Options;
        using var db = new WmsDbContext(options);
        db.Database.EnsureCreated();

        db.SyncUsers.Add(new WmsSyncUser { Id = 99, UmcUserId = 99, UserName = "existing", Status = 1 });
        db.SaveChanges();

        WmsDbSeeder.Seed(db);

        db.Warehouses.Any(x => x.WarehouseCode == "WH-DE01").Should().BeTrue("存量库也应补上演示仓");
        db.BondedLedgers.Any(x => x.RefNo == "ASN-DEMO-0005").Should().BeTrue("存量库也应补上流水账案例");
        db.ReceivingDiffs.Any(x => x.Reason == "承运商装卸短装（演示）").Should().BeTrue("存量库也应补上差异案例");
        db.Inventories.Any(x => x.ProductCode == DemoPlmCatalog.Dress.SkuCode).Should().BeTrue("存量库也应补上演示库存");
        // 基础种子不应在存量库重复执行
        db.Warehouses.Any(x => x.WarehouseCode == "WH-001").Should().BeFalse();
    }
}
