using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using OctopusMES.Api.Persistence;
using OctopusMES.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusMES.Api.Tests;

/// <summary>
/// MRP 净算验收：销售需求扣正在制供应后再展开 BOM；共享物料汇总后只建议一次采购。
/// </summary>
public class MrpTests : IClassFixture<MesTestFactory>
{
    private readonly MesTestFactory _factory;
    public MrpTests(MesTestFactory factory) => _factory = factory;

    private static MrpStockRow Stock(string code, decimal qty, string? unit = null) =>
        new(code, code, unit, qty);

    private static IEnumerable<MrpStockRow> BlindBoxStocks() =>
    [
        Stock("MAT-EY-001", 600m, "个"), Stock("MAT-EY-002", 600m, "个"), Stock("MAT-EY-003", 1200m, "张"),
    ];

    [Fact]
    public async Task SeededMrpRuns_AreLinkedToCurrentProductsAndBoms()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();
        var runs = await db.MrpRuns.Where(x => x.RunCode.StartsWith("MRP-DEMO-")).OrderBy(x => x.RunCode).ToListAsync();
        runs.Select(x => x.RunCode).Should().Equal("MRP-DEMO-001", "MRP-DEMO-002");
        var first = JsonSerializer.Deserialize<MrpRunResult>(runs[0].ResultJson)!;
        first.Status.Should().Be("completed");
        first.Suggestions.Should().Contain(x => x.Type == "make" && x.ItemCode == "MC-FRXX-LM-054-A" && x.NetQty == 1500m);
        first.Suggestions.Where(x => x.Type == "buy").Should().HaveCount(3);
        first.Warnings.Should().BeEmpty();
        var second = JsonSerializer.Deserialize<MrpRunResult>(runs[1].ResultJson)!;
        second.Status.Should().Be("partial");
        second.Warnings.Should().ContainSingle(x => x.Contains("SKU-NOT-FOUND"));
        (await db.Products.AnyAsync(x => x.ProductCode == first.Suggestions[0].ItemCode)).Should().BeTrue();
        var seeded = await db.MrpRuns.SingleAsync(x => x.RunCode == "MRP-DEMO-001");
        JsonSerializer.Deserialize<MrpRunResult>(seeded.ResultJson)!.RunId.Should().Be(seeded.RunId);
    }

    [Fact]
    public async Task Run_OrderDrivenDemand_NetsOpenProduction_AndExplodesBomWithLoss()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();
        var upstream = new FakeUpstream(new(
            [new("SO-MRP-001", "paid", "MC-FRXX-LM-054-A", "鸣潮·凡人联名盲盒", 2000m, 9001L, DateTime.UtcNow)],
            BlindBoxStocks().ToList(), []));
        var svc = new MesMrpService(db, upstream, NullLogger<MesMrpService>.Instance);

        var result = await svc.RunAsync(1);

        result.Status.Should().Be("completed");
        result.DemandLineCount.Should().Be(1);
        var make = result.Suggestions.Should().ContainSingle(x => x.Type == "make").Subject;
        make.ItemCode.Should().Be("MC-FRXX-LM-054-A");
        make.NetQty.Should().Be(1500m, "需求 2000 减去已释放生产订单 500");
        var buy = result.Suggestions.Where(x => x.Type == "buy").ToDictionary(x => x.ItemCode);
        buy.Should().HaveCount(3);
        buy["MAT-EY-001"].NetQty.Should().Be(945m);
        buy["MAT-EY-002"].NetQty.Should().Be(930m);
        buy["MAT-EY-003"].NetQty.Should().Be(1830m);

        var persisted = await svc.GetRunAsync(result.RunId);
        persisted.Should().NotBeNull();
        persisted!.Suggestions.Should().HaveCount(4);
        (await svc.ListRunsAsync()).Should().Contain(x => x.RunId == result.RunId);
    }

    [Fact]
    public async Task Run_FullyCoveredByOpenProduction_ProducesNoNewSuggestion()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();
        var upstream = new FakeUpstream(new(
            [new("SO-MRP-002", "paid", "MC-FRXX-LM-054-A", "鸣潮·凡人联名盲盒", 500m, 9001L, DateTime.UtcNow)],
            BlindBoxStocks().ToList(), []));
        var svc = new MesMrpService(db, upstream, NullLogger<MesMrpService>.Instance);

        var result = await svc.RunAsync(1);

        result.Suggestions.Should().BeEmpty("在制 500 已完全覆盖需求，不应重复建议生产或采购");
        result.Status.Should().Be("completed");
    }

    [Fact]
    public async Task Run_UnmappedSku_IsReportedWithoutCrashing()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();
        var upstream = new FakeUpstream(new(
            [new("SO-MRP-X", "paid", "NO-SUCH-SKU", "无主数据商品", 10m, null, DateTime.UtcNow)],
            [], []));
        var svc = new MesMrpService(db, upstream, NullLogger<MesMrpService>.Instance);

        var result = await svc.RunAsync(1);

        result.Status.Should().Be("partial");
        result.Warnings.Should().ContainSingle(x => x.Contains("NO-SUCH-SKU"));
        result.Suggestions.Should().BeEmpty();
    }

    [Fact]
    public async Task Api_AdminRun_PersistsAndCanBeQueried()
    {
        var upstream = new FakeUpstream(new(
            [new("SO-MRP-API", "paid", "MC-FRXX-LM-054-A", "鸣潮·凡人联名盲盒", 2000m, 9001L, DateTime.UtcNow)],
            BlindBoxStocks().ToList(), []));
        using var baseFactory = new MesTestFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
            b.ConfigureServices(s =>
            {
                s.RemoveAll<IMrpUpstreamClient>();
                s.AddSingleton<IMrpUpstreamClient>(upstream);
            }));
        using var client = factory.CreateClient();
        var create = await client.PostAsync("/api/mrp/runs", null);
        var createDoc = await create.Content.ReadFromJsonAsync<JsonDocument>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        createDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, createDoc.RootElement.ToString());
        var data = createDoc.RootElement.GetProperty("data");
        data.GetProperty("suggestions").GetArrayLength().Should().Be(4);
        var runId = data.GetProperty("runId").GetInt64();
        var detail = await (await client.GetAsync($"/api/mrp/runs/{runId}"))
            .Content.ReadFromJsonAsync<JsonDocument>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        detail!.RootElement.GetProperty("data").GetProperty("suggestions").GetArrayLength().Should().Be(4);
    }

    [Fact]
    public async Task Release_CreatesDraftProductionOrdersAndPurchaseRequisition_AndIsIdempotent()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();
        var upstream = new FakeUpstream(new(
            [new("SO-MRP-REL", "paid", "MC-FRXX-LM-054-A", "鸣潮·凡人联名盲盒", 2000m, 9001L, DateTime.UtcNow.AddDays(10))],
            BlindBoxStocks().ToList(), []));
        var svc = new MesMrpService(db, upstream, NullLogger<MesMrpService>.Instance);
        var run = await svc.RunAsync(1);
        var beforeOrders = await db.ProductionOrders.CountAsync();
        var beforeRequisitions = await db.PurchaseRequisitions.CountAsync();

        var (release, error) = await svc.ReleaseAsync(run.RunId, 1);

        error.Should().BeNull();
        release.Should().NotBeNull();
        release!.ProductionOrderIds.Should().ContainSingle();
        release.PurchaseRequisitionId.Should().NotBeNull();
        release.PurchaseRequisitionItemCount.Should().Be(3);
        (await db.ProductionOrders.CountAsync()).Should().Be(beforeOrders + 1);
        var order = await db.ProductionOrders.SingleAsync(x => x.ProductionOrderId == release.ProductionOrderIds[0]);
        order.PlannedQty.Should().Be(1500m);
        order.Status.Should().Be("draft");
        order.ProductId.Should().Be(1);
        var pr = await db.PurchaseRequisitions.Include(x => x.Items)
            .SingleAsync(x => x.RequisitionId == release.PurchaseRequisitionId);
        pr.Status.Should().Be("draft");
        pr.SourceType.Should().Be("mrp");
        pr.SourceRunId.Should().Be(run.RunId);
        pr.Items.Should().HaveCount(3);
        pr.Items.Single(x => x.MaterialCode == "MAT-EY-003").Quantity.Should().Be(1830m);

        var (again, againError) = await svc.ReleaseAsync(run.RunId, 1);
        againError.Should().BeNull();
        again!.ReleaseId.Should().Be(release.ReleaseId);
        again.ProductionOrderIds.Should().Equal(release.ProductionOrderIds);
        again.PurchaseRequisitionId.Should().Be(release.PurchaseRequisitionId);
        (await db.PurchaseRequisitions.CountAsync()).Should().Be(beforeRequisitions + 1);
        (await db.ProductionOrders.CountAsync()).Should().Be(beforeOrders + 1);
    }

    [Fact]
    public async Task Requisition_SubmitApproveConvert_CreatesOnePricedDraftPurchaseOrder()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();
        var svc = scope.ServiceProvider.GetRequiredService<PurchaseRequisitionService>();
        var supplierId = await db.Suppliers.Select(x => x.SupplierId).FirstAsync();
        var pr = new MesPurchaseRequisition
        {
            RequisitionCode = $"PR-UNIT-{Guid.NewGuid():N}"[..24], Status = "draft", SourceType = "test",
            RequestedBy = 1, RequestedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            Items =
            [
                new() { MaterialCode = "T-1", MaterialName = "测试采购件 1", Unit = "件", Quantity = 10m },
                new() { MaterialCode = "T-2", MaterialName = "测试采购件 2", Unit = "件", Quantity = 5m },
            ],
        };
        db.PurchaseRequisitions.Add(pr);
        await db.SaveChangesAsync();

        (await svc.ConvertToPurchaseOrderAsync(pr.RequisitionId,
            new ConvertRequisitionRequest(supplierId, []), 1)).Error.Should().Contain("已审批");
        (await svc.SubmitAsync(pr.RequisitionId)).Error.Should().BeNull();
        (await svc.ApproveAsync(pr.RequisitionId)).Error.Should().BeNull();
        var result = await svc.ConvertToPurchaseOrderAsync(pr.RequisitionId,
            new ConvertRequisitionRequest(supplierId,
                [new RequisitionPriceInput(pr.Items[0].ItemId, 12.5m), new RequisitionPriceInput(pr.Items[1].ItemId, 3m)]), 1);

        result.Error.Should().BeNull();
        result.PurchaseOrder.Should().NotBeNull();
        result.PurchaseOrder!.Status.Should().Be("draft");
        result.PurchaseOrder.TotalAmount.Should().Be(140m);
        result.PurchaseOrder.Items.Should().HaveCount(2);
        var stored = await db.PurchaseRequisitions.SingleAsync(x => x.RequisitionId == pr.RequisitionId);
        stored.Status.Should().Be("converted");
        stored.ConvertedPurchaseOrderId.Should().Be(result.PurchaseOrder.PurchaseId);

        var again = await svc.ConvertToPurchaseOrderAsync(pr.RequisitionId,
            new ConvertRequisitionRequest(supplierId, []), 1);
        again.Error.Should().BeNull();
        again.PurchaseOrder!.PurchaseId.Should().Be(result.PurchaseOrder.PurchaseId);
        (await db.PurchaseOrders.CountAsync(x => x.Remark == $"由采购申请 {pr.RequisitionCode} 转入")).Should().Be(1);
    }

    [Fact]
    public async Task Atp_UsesOnHandMinusFirmDemand_AndCountsOpenSupplyOnlyByRequiredDate()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();
        var sku = $"ATP-{Guid.NewGuid():N}"[..18];
        var product = new MesProduct { ProductCode = sku, ProductName = "ATP 测试品", Status = "active", CreatedAt = DateTime.UtcNow };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        var due = new DateTime(2030, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        db.ProductionOrders.Add(new MesProductionOrder
        {
            ProductionOrderCode = $"MO-ATP-{Guid.NewGuid():N}"[..24], ProductId = product.ProductId,
            PlannedQty = 100m, CompletedQty = 0m, DueDate = due, Status = "released", Priority = 50,
            CreatedBy = 1, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        var snapshot = new MrpInputSnapshot(
            [new("SO-ATP", "paid", sku, "ATP 测试品", 50m, null, DateTime.UtcNow)],
            [new MrpStockRow(sku, "ATP 测试品", "件", 20m)], []);
        var svc = new MesMrpService(db, new FakeUpstream(snapshot), NullLogger<MesMrpService>.Instance);

        var before = await svc.QueryAtpAsync(sku, 20m, due.AddDays(-1));
        before.Error.Should().BeNull();
        before.Result!.AvailableNow.Should().Be(0m, "库存 20 已被已付款需求 50 占用");
        before.Result.CanPromiseNow.Should().BeFalse();
        before.Result.OpenSupplyByDate.Should().Be(0m, "计划完工日在需求日之后，不能算交期前供应");
        before.Result.CanPromiseByDate.Should().BeFalse();

        var after = await svc.QueryAtpAsync(sku, 60m, due);
        after.Result!.OpenSupplyByDate.Should().Be(100m);
        after.Result.ProjectedByDate.Should().Be(70m, "20 在手 + 100 在制 - 50 已承诺");
        after.Result.CanPromiseNow.Should().BeFalse();
        after.Result.CanPromiseByDate.Should().BeTrue();
        var tooMuch = await svc.QueryAtpAsync(sku, 80m, due);
        tooMuch.Result!.CanPromiseByDate.Should().BeFalse();
        tooMuch.Result.ShortfallByDate.Should().Be(10m);
    }

    private sealed class FakeUpstream(MrpInputSnapshot snapshot) : IMrpUpstreamClient
    {
        public Task<MrpInputSnapshot> LoadAsync(CancellationToken ct = default) => Task.FromResult(snapshot);
    }
}
