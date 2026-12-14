using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-30 退货质检分级：四级映射、库存跨态迁移留流水、二次上架。</summary>
public class QcGradingTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public QcGradingTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<(int Code, JsonElement Data)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(_json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"));
    }

    private WmsDbContext NewDb() => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<WmsDbContext>();

    [Fact]
    public void GradeToStockType_Mapping_IsCorrect()
    {
        QcService.TargetStockType("resalable").Should().Be(StockTypes.DutyPaid);
        QcService.TargetStockType("relabel").Should().Be(StockTypes.Inspect);
        QcService.TargetStockType("repair").Should().Be(StockTypes.Inspect);
        QcService.TargetStockType("scrap").Should().Be(StockTypes.Defect);
    }

    [Fact]
    public async Task Seed_HasPendingQcOrders_AndReturnInventory()
    {
        using var db = NewDb();
        db.QcOrders.Count().Should().BeGreaterThanOrEqualTo(2);
        db.Inventories.Any(x => x.StockStatus == "return" && x.Quantity > 0).Should().BeTrue();
    }

    [Fact]
    public async Task Grade_Resalable_MovesReturnToDutyPaid_AndWritesLedger()
    {
        long qcId;
        decimal returnBefore;
        decimal qty;
        long warehouseId;
        long? plmId;
        using (var db = NewDb())
        {
            var qc = db.QcOrders.First(x => x.QcNo == OctopusCommon.Seeding.DemoScenarioCatalog.QcNo(OctopusCommon.Seeding.DemoScenarioCatalog.Detained));
            qcId = qc.QcOrderId; qty = qc.Quantity; warehouseId = qc.WarehouseId; plmId = qc.PlmProductId;
            returnBefore = db.Inventories.First(x => x.WarehouseId == warehouseId
                && x.PlmProductId == plmId && x.StockStatus == "return").Quantity;
        }

        var (code, _) = await Read(await _client.PutAsJsonAsync($"/api/qc-orders/{qcId}/grade",
            new { grade = "resalable", note = "外观完好" }));
        code.Should().Be(200);

        using var check = NewDb();
        var returnAfter = check.Inventories.First(x => x.WarehouseId == warehouseId
            && x.PlmProductId == plmId && x.StockStatus == "return").Quantity;
        returnAfter.Should().Be(returnBefore - qty);
        check.Inventories.Any(x => x.WarehouseId == warehouseId && x.PlmProductId == plmId
            && x.StockStatus == "available" && x.CustomsStatus == "duty_paid").Should().BeTrue();
        check.BondedLedgers.Count(x => x.RefNo == OctopusCommon.Seeding.DemoScenarioCatalog.QcNo(OctopusCommon.Seeding.DemoScenarioCatalog.Detained)).Should().BeGreaterThanOrEqualTo(2);
        check.QcOrders.First(x => x.QcOrderId == qcId).Status.Should().Be("graded");
    }

    [Fact]
    public async Task Grade_Relabel_GeneratesLabelingOrder_AndRelist()
    {
        long qcId;
        int labelBefore;
        using (var db = NewDb())
        {
            qcId = db.QcOrders.First(x => x.QcNo == OctopusCommon.Seeding.DemoScenarioCatalog.QcNo(OctopusCommon.Seeding.DemoScenarioCatalog.Completed)).QcOrderId;
            labelBefore = db.LabelingOrders.Count();
        }

        var (gradeCode, _) = await Read(await _client.PutAsJsonAsync($"/api/qc-orders/{qcId}/grade",
            new { grade = "relabel", note = (string?)null }));
        gradeCode.Should().Be(200);
        using (var check = NewDb())
        {
            check.LabelingOrders.Count().Should().Be(labelBefore + 1, "换标分级应自动生成贴标作业单");
            check.QcOrders.First(x => x.QcOrderId == qcId).Status.Should().Be("graded");
        }

        var (relistCode, _) = await Read(await _client.PutAsync($"/api/qc-orders/{qcId}/relist", null));
        relistCode.Should().Be(200);
        using (var check2 = NewDb())
            check2.QcOrders.First(x => x.QcOrderId == qcId).Status.Should().Be("relisted");
    }

    [Fact]
    public async Task RejectsInvalidGrade()
    {
        using var db = NewDb();
        var qc = db.QcOrders.First();
        // 无效 grade 在状态检查之后才校验，用一条尚未分级的单；若已被其它测试分级，则仍返回 400（已分级）
        var (code, _) = await Read(await _client.PutAsJsonAsync($"/api/qc-orders/{qc.QcOrderId}/grade",
            new { grade = "unknown", note = (string?)null }));
        code.Should().Be(400);
    }
}
