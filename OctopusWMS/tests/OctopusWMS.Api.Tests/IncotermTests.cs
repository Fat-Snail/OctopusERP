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
/// FIX-07 贸易术语落库：出库单/头程单 Incoterm 字段、DDP/DDU 税费口径、
/// 创建规范化兜底、合单禁止混装、存量库列级自愈。
/// </summary>
public class IncotermTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public IncotermTests(WmsTestFactory factory)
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

    private static long CreateOutbound(WmsDbContext db, string incoterm, int qty = 1)
    {
        var order = new WmsOutboundOrder
        {
            OutboundType = "sales",
            WarehouseId = db.Warehouses.First(x => x.WarehouseCode == "WH-CN-NINGBO").WarehouseId,
            StockType = "bonded", Status = "pending", DestinationCountry = "DE", CurrencyCode = "USD",
            Incoterm = incoterm, CreatedBy = 1, CreatedAt = DateTime.UtcNow,
            Items = new List<WmsOutboundItem>
            {
                new() { PlmProductId = DemoPlmCatalog.Dress.ProductId,
                    ProductName = DemoPlmCatalog.Dress.ProductName, RequestedQty = qty },
            },
        };
        db.OutboundOrders.Add(order);
        db.SaveChanges();
        return order.OutboundId;
    }

    [Fact]
    public void Incoterms_Normalize_And_Validate()
    {
        Incoterms.Normalize(null).Should().Be("DDP");
        Incoterms.Normalize("  ").Should().Be("DDP");
        Incoterms.Normalize(" ddu ").Should().Be("DDU");
        Incoterms.Normalize("Ddp").Should().Be("DDP");
        Incoterms.IsValid("DDP").Should().BeTrue();
        Incoterms.IsValid("ddu").Should().BeTrue();
        Incoterms.IsValid("FOB").Should().BeFalse();
        Incoterms.IsValid(null).Should().BeTrue(); // 空值走 DDP 兜底
    }

    [Fact]
    public async Task QuoteOutbound_Ddu_ExcludesVat_ReadsOrderValue()
    {
        // FIX-07：DDU 出库单预估只含关税，不含 VAT；税费口径取自单据落库值。
        long outboundId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            outboundId = CreateOutbound(db, "DDU");
        }

        var (code, data, msg) = await Read(await _client.PostAsJsonAsync($"/api/tax/quote/outbound/{outboundId}", new { }));
        code.Should().Be(200, msg);
        data.GetProperty("incoterm").GetString().Should().Be("DDU", "快照应记录单据实际贸易术语");
        data.GetProperty("dutyAmount").GetDecimal().Should().BeGreaterThan(0);
        data.GetProperty("vatAmount").GetDecimal().Should().Be(0m, "DDU 由买方承担税费，预估不含 VAT");
        data.GetProperty("totalTax").GetDecimal().Should().Be(data.GetProperty("dutyAmount").GetDecimal());
    }

    [Fact]
    public async Task QuoteOutbound_Ddp_IncludesVat()
    {
        long outboundId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            outboundId = CreateOutbound(db, "DDP");
        }

        var (code, data, msg) = await Read(await _client.PostAsJsonAsync($"/api/tax/quote/outbound/{outboundId}", new { }));
        code.Should().Be(200, msg);
        data.GetProperty("incoterm").GetString().Should().Be("DDP");
        data.GetProperty("vatAmount").GetDecimal().Should().BeGreaterThan(0m, "DDP 含 VAT");
        data.GetProperty("totalTax").GetDecimal().Should().BeGreaterThan(data.GetProperty("dutyAmount").GetDecimal());
    }

    [Fact]
    public async Task QuoteOutbound_InvalidIncoterm_FallsBackToDdp()
    {
        // 历史脏数据（如 FOB / 空串）兜底为 DDP，不得误判为 DDU 漏算 VAT。
        long outboundId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            outboundId = CreateOutbound(db, "FOB");
        }

        var (code, data, msg) = await Read(await _client.PostAsJsonAsync($"/api/tax/quote/outbound/{outboundId}", new { }));
        code.Should().Be(200, msg);
        data.GetProperty("incoterm").GetString().Should().Be("DDP");
        data.GetProperty("vatAmount").GetDecimal().Should().BeGreaterThan(0m);
    }

    [Fact]
    public async Task CreateOutbound_NormalizesIncoterm()
    {
        var payload = new
        {
            outboundType = "sales", warehouseId = 1, stockType = "duty_paid",
            incoterm = " ddu ", destinationCountry = "DE", currencyCode = "USD",
            recipient = "测试", shipAddress = "测试地址", createdBy = 1,
            items = new[] { new { plmProductId = DemoPlmCatalog.Dress.ProductId, productName = "测试商品", requestedQty = 1m } },
        };
        var (code, data, msg) = await Read(await _client.PostAsJsonAsync("/api/outbound", payload));
        code.Should().Be(200, msg);
        data.GetProperty("incoterm").GetString().Should().Be("DDU", "创建时规范化为大写");

        var outboundId = data.GetProperty("outboundId").GetInt64();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.OutboundOrders.Find(outboundId)!.Incoterm.Should().Be("DDU");
    }

    [Fact]
    public async Task CreateOutbound_InvalidIncoterm_FallsBackToDdp()
    {
        var payload = new
        {
            outboundType = "sales", warehouseId = 1, stockType = "duty_paid",
            incoterm = "EXW", destinationCountry = "DE", currencyCode = "USD",
            createdBy = 1,
            items = new[] { new { plmProductId = DemoPlmCatalog.Dress.ProductId, productName = "测试商品", requestedQty = 1m } },
        };
        var (code, data, msg) = await Read(await _client.PostAsJsonAsync("/api/outbound", payload));
        code.Should().Be(200, msg);
        data.GetProperty("incoterm").GetString().Should().Be("DDP", "非法术语兜底 DDP");
    }

    [Fact]
    public async Task CreateHeadway_PersistsIncoterm()
    {
        var payload = new
        {
            transportMode = "sea", incoterm = "DDU", originWarehouseId = 1, destinationWarehouseId = 4,
            packageCount = 1, grossWeight = 1m,
            items = new[] { new { plmProductId = DemoPlmCatalog.Dress.ProductId, productName = "测试商品", quantity = 1m, packageCount = 1 } },
        };
        var (code, data, msg) = await Read(await _client.PostAsJsonAsync("/api/headway", payload));
        code.Should().Be(200, msg);
        data.GetProperty("incoterm").GetString().Should().Be("DDU");

        var shipmentId = data.GetProperty("shipmentId").GetInt64();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.HeadwayShipments.Find(shipmentId)!.Incoterm.Should().Be("DDU");
    }

    [Fact]
    public async Task MergeOutbound_RejectsMixedIncoterm()
    {
        // FIX-07：DDP 与 DDU 税费口径不同，禁止混装合单。
        long ddpId, dduId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            ddpId = CreateOutbound(db, "DDP");
            dduId = CreateOutbound(db, "DDU");
        }
        var (code, _, msg) = await Read(await _client.PostAsJsonAsync("/api/outbound/merge", new { ids = new[] { ddpId, dduId } }));
        code.Should().Be(400);
        msg.Should().Contain("贸易术语");
    }

    [Fact]
    public void SeedSchema_LegacyDbGetsIncotermColumns()
    {
        // ADR-007 列级自愈：模拟存量库缺失两列，Seed 应就地补齐且默认值 DDP。
        var conn = new SqliteConnection($"Data Source=incoterm_legacy_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        conn.Open();
        try
        {
            var options = new DbContextOptionsBuilder<WmsDbContext>().UseSqlite(conn).Options;
            using (var db = new WmsDbContext(options))
            {
                db.Database.EnsureCreated();
                // 模拟存量库：物理删除两张表的 Incoterm 列（EnsureCreated 会按当前模型建全列）。
                foreach (var table in new[] { "wms_outbound_order", "wms_headway_shipment" })
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $"ALTER TABLE {table} DROP COLUMN Incoterm";
                    cmd.ExecuteNonQuery();
                }
                // Seed 内的 EnsureSchema 在早退之前执行，应就地补回两列。
                WmsDbSeeder.Seed(db);
            }

            void AssertColumn(string table)
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name='Incoterm'";
                Convert.ToInt32(cmd.ExecuteScalar()).Should().Be(1, $"{table} 应补齐 Incoterm 列");
                cmd.CommandText = $"SELECT sql FROM sqlite_master WHERE type='table' AND name='{table}'";
                (cmd.ExecuteScalar() as string)!.Should().Contain("DEFAULT 'DDP'");
            }
            AssertColumn("wms_outbound_order");
            AssertColumn("wms_headway_shipment");
        }
        finally
        {
            conn.Close();
        }
    }
}
