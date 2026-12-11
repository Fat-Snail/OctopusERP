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
/// FIX-08 阶段 0：逆向跨境退货领域模型——四类退货方式 / 税务处理规范化、默认申报值、
/// 退货进口报关单据（draft + 幂等）、refund_only 不入库、存量库自愈补列。
/// </summary>
public class RmaCrossBorderTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public RmaCrossBorderTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<(int Code, JsonElement Data)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"));
    }

    private WmsDbContext NewDb() => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<WmsDbContext>();

    // ── 规范化 ────────────────────────────────────────────────

    [Theory]
    [InlineData("refund_only", "refund_only")]
    [InlineData("REEXPORT", "reexport")]
    [InlineData("Repair_Return", "repair_return")]
    [InlineData("bogus", "local_return")]
    [InlineData(null, "local_return")]
    public void NormalizeReturnMode_FallsBackSafely(string? input, string expected)
        => RmaService.NormalizeReturnMode(input).Should().Be(expected);

    [Theory]
    [InlineData("refund", "refund")]
    [InlineData("EXEMPT", "exempt")]
    [InlineData("bogus", "none")]
    [InlineData(null, "none")]
    public void NormalizeTaxHandling_FallsBackSafely(string? input, string expected)
        => RmaService.NormalizeTaxHandling(input).Should().Be(expected);

    // ── 创建默认值 ────────────────────────────────────────────

    [Fact]
    public async Task Create_AppliesConservativeDefaults()
    {
        using var db = NewDb();
        var wh = db.Warehouses.First();
        var (code, data) = await Read(await _client.PostAsJsonAsync("/api/rma", new
        {
            warehouseId = wh.WarehouseId, productName = "退货 T 恤", quantity = 2,
            returnMode = "BOGUS", taxHandling = "NOPE", customsRegime = "9999", reason = "测试",
        }));
        code.Should().Be(200);
        data.GetProperty("returnMode").GetString().Should().Be("local_return");
        data.GetProperty("taxHandling").GetString().Should().Be("none");
        data.GetProperty("customsRegime").GetString().Should().Be("9610");
        data.GetProperty("currency").GetString().Should().Be(wh.CurrencyCode);
        data.GetProperty("declaredValue").GetDecimal().Should().Be(0m, "缺省申报价值用 0，不臆造金额");
    }

    // ── 退货进口报关单据 ──────────────────────────────────────

    [Fact]
    public async Task ImportDoc_Reexport_GeneratesDraft_AndIsIdempotent()
    {
        long rmaId;
        using (var db = NewDb())
        {
            var wh = db.Warehouses.First();
            var (code, data) = await Read(await _client.PostAsJsonAsync("/api/rma", new
            {
                warehouseId = wh.WarehouseId, productName = "退运商品", quantity = 1,
                returnMode = "reexport", taxHandling = "refund", declaredValue = 120m,
                currency = "USD", hsCode = "8517130000", reason = "退运",
            }));
            code.Should().Be(200);
            rmaId = data.GetProperty("rmaId").GetInt64();
        }

        var (c1, _) = await Read(await _client.PostAsJsonAsync($"/api/rma/{rmaId}/import-doc", new { }));
        c1.Should().Be(200);
        var (c2, _) = await Read(await _client.PostAsJsonAsync($"/api/rma/{rmaId}/import-doc", new { }));
        c2.Should().Be(200, "重复生成应幂等");

        using (var db = NewDb())
        {
            var rma = db.Rmas.Single(x => x.RmaId == rmaId);
            rma.ImportCustomsDocId.Should().NotBeNull();
            var doc = db.CustomsDocuments.Single(x => x.DocId == rma.ImportCustomsDocId);
            doc.DocType.Should().Be("return_import_declaration");
            doc.Status.Should().Be("draft", "不伪造清关放行状态");
            doc.DeclareJson.Should().Contain("8517130000");
            using var jd = JsonDocument.Parse(doc.DeclareJson);
            var line = jd.RootElement.GetProperty("lines")[0];
            line.GetProperty("ProductName").GetString().Should().Be("退运商品");
            line.GetProperty("DeclareValue").GetDecimal().Should().Be(120m);
            db.CustomsDocuments.Count(x => x.DocType == "return_import_declaration"
                && x.Remark!.Contains(rma.RmaNo)).Should().Be(1, "幂等：仅一张单据");
        }
    }

    [Fact]
    public async Task ImportDoc_LocalReturn_IsRejected()
    {
        long rmaId;
        using (var db = NewDb())
        {
            var wh = db.Warehouses.First();
            var (_, data) = await Read(await _client.PostAsJsonAsync("/api/rma", new
            {
                warehouseId = wh.WarehouseId, productName = "本地退货", quantity = 1, reason = "测试",
            }));
            rmaId = data.GetProperty("rmaId").GetInt64();
        }
        var (code, _) = await Read(await _client.PostAsJsonAsync($"/api/rma/{rmaId}/import-doc", new { }));
        code.Should().Be(400, "本地退货无需进口报关");
    }

    // ── refund_only 不入库 ──────────────────────────────────

    [Fact]
    public async Task Receive_RefundOnly_DoesNotCreateInbound()
    {
        long rmaId;
        using (var db = NewDb())
        {
            var wh = db.Warehouses.First();
            var (_, data) = await Read(await _client.PostAsJsonAsync("/api/rma", new
            {
                warehouseId = wh.WarehouseId, productName = "仅退款商品", quantity = 1,
                returnMode = "refund_only", reason = "测试",
            }));
            rmaId = data.GetProperty("rmaId").GetInt64();
        }
        var (receiveCode, _) = await Read(await _client.PostAsJsonAsync($"/api/rma/{rmaId}/receive", new { }));
        receiveCode.Should().Be(200);

        using (var db = NewDb())
        {
            var rma = db.Rmas.Single(x => x.RmaId == rmaId);
            rma.Status.Should().Be("received");
            rma.InboundCode.Should().BeNull("仅退款不生成入库单");
        }
    }

    // ── 存量库自愈补列 ──────────────────────────────────────

    [Fact]
    public void Seed_LegacyDbGetsRmaCrossBorderColumns()
    {
        var conn = new SqliteConnection("Data Source=rma_legacy;Mode=Memory;Cache=Shared");
        conn.Open();
        try
        {
            // 用 EF 建全套表（含新列），再删掉新列模拟存量库，Seed 应自愈补回。
            var options = new DbContextOptionsBuilder<WmsDbContext>().UseSqlite(conn).Options;
            using (var db = new WmsDbContext(options))
            {
                db.Database.EnsureCreated();
                foreach (var col in new[] { "ReturnMode", "TaxHandling", "DeclaredValue", "Currency",
                                           "HsCode", "CustomsRegime", "ImportCustomsDocId", "RepairOutboundCode" })
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $"ALTER TABLE wms_rma DROP COLUMN {col}";
                    cmd.ExecuteNonQuery();
                }
                WmsDbSeeder.Seed(db);

                using var check = conn.CreateCommand();
                check.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('wms_rma') WHERE name='ReturnMode'";
                Convert.ToInt32(check.ExecuteScalar()).Should().Be(1, "存量库应补齐 ReturnMode 列");
                check.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('wms_rma') WHERE name='ImportCustomsDocId'";
                Convert.ToInt32(check.ExecuteScalar()).Should().Be(1, "存量库应补齐 ImportCustomsDocId 列");
            }
        }
        finally
        {
            conn.Close();
        }
    }
}
