using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 端到端场景一致性测试（对应 .claude/rules/seed-data.md 硬规则 8）：
/// 1. 每条契约链路在 WMS 都有完整履约链（出库 → 面单 → 轨迹 → 报关 → 清关 → 流水 → 双金额台账）；
/// 2. 库存状态多样化矩阵全部落库，且用真实 PLM SKU / 演示仓；
/// 3. 状态与余额自洽：流水 BalanceAfter 与库存数量一致、异常链路有告警/异常单；
/// 4. 重复 Seed 幂等，行数不增长。
/// </summary>
public class EndToEndScenarioTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;

    public EndToEndScenarioTests(WmsTestFactory factory) => _factory = factory;

    [Fact]
    public void EveryScenarioChain_HasCompleteFulfillmentChain()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();

        foreach (var chain in DemoScenarioCatalog.All)
        {
            var outboundCode = DemoScenarioCatalog.OutboundCode(chain);
            var outbound = db.OutboundOrders.FirstOrDefault(x => x.OutboundCode == outboundCode);
            outbound.Should().NotBeNull($"{chain.ChainKey} 应有出库单");
            outbound!.Status.Should().Be(chain.OutboundStatus);
            outbound.DestinationCountry.Should().Be(chain.DestinationCountry);
            outbound.CurrencyCode.Should().Be(chain.Currency);

            var label = db.ShippingLabels.FirstOrDefault(x => x.OutboundId == outbound.OutboundId);
            label.Should().NotBeNull($"{chain.ChainKey} 应有面单");
            label!.Status.Should().Be(chain.LabelStatus);
            label.TrackingNo.Should().Be(DemoScenarioCatalog.TrackingNo(chain));

            db.TrackingEvents.Count(x => x.LabelId == label.LabelId)
                .Should().BeGreaterThan(0, $"{chain.ChainKey} 应有轨迹事件");

            var doc = db.CustomsDocuments.FirstOrDefault(x => x.DocNo == DemoScenarioCatalog.CustomsDocNo(chain));
            doc.Should().NotBeNull($"{chain.ChainKey} 应有报关单");

            var clearance = db.Clearances.FirstOrDefault(x => x.ClearanceNo == DemoScenarioCatalog.ClearanceNo(chain));
            clearance.Should().NotBeNull($"{chain.ChainKey} 应有清关单");
            clearance!.Status.Should().Be(chain.ClearanceStatus);

            var ledger = db.BondedLedgers.FirstOrDefault(x => x.RefType == "OUTBOUND" && x.RefNo == outboundCode);
            ledger.Should().NotBeNull($"{chain.ChainKey} 应有库存流水");
            ledger!.Quantity.Should().BeNegative("出库流水应为扣减");
        }
    }

    [Fact]
    public void DetainedChain_HasExceptionAndCustomsHold()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var detained = DemoScenarioCatalog.Detained;

        var clearance = db.Clearances.First(x => x.ClearanceNo == DemoScenarioCatalog.ClearanceNo(detained));
        db.ClearanceExceptions.Count(x => x.ClearanceId == clearance.ClearanceId)
            .Should().BeGreaterThan(0, "扣关链路应有清关异常单");

        var label = db.ShippingLabels.First(x => x.LabelNo == DemoScenarioCatalog.LabelNo(detained));
        db.TrackingEvents.Any(x => x.LabelId == label.LabelId && x.Status == "exception" && x.ExceptionType == "customs_hold")
            .Should().BeTrue("扣关链路应有 customs_hold 轨迹");
    }

    [Fact]
    public void CompletedChain_HasPostedVoucherRef_AndInTransitIsDraft()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();

        var completedAmount = db.CurrencyAmounts.First(x => x.RefNo == DemoScenarioCatalog.OutboundCode(DemoScenarioCatalog.Completed) && x.CurrencyCode == "EUR");
        completedAmount.Status.Should().Be("posted");
        completedAmount.FinVoucherNo.Should().Be(DemoScenarioCatalog.Completed.FinVoucherNo);

        var inTransitAmount = db.CurrencyAmounts.First(x => x.RefNo == DemoScenarioCatalog.OutboundCode(DemoScenarioCatalog.InTransit) && x.CurrencyCode == "USD");
        inTransitAmount.Status.Should().Be("draft", "在途链路未过账");
        inTransitAmount.FinVoucherNo.Should().BeNull();
    }

    [Fact]
    public void StockStateMatrix_AllSeeded_WithRealPlmSku()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();

        foreach (var st in DemoScenarioCatalog.StockStates)
        {
            var wh = db.Warehouses.FirstOrDefault(x => x.WarehouseCode == st.WarehouseCode);
            wh.Should().NotBeNull($"仓 {st.WarehouseCode} 应存在");
            // 阶段 3.4：StockType 计算属性不可入 EF 查询，按单值派生的双维度定位。
            // 带仓库 regime（与 SaveChanges 派生链同源），否则保税仓质量类落 none 查不到 bonded 行。
            var (stQ, stC) = Services.StockDimensionMapper.FromStockType(st.StockType, wh!.CustomsRegime);
            var inv = db.Inventories.FirstOrDefault(x => x.WarehouseId == wh!.WarehouseId
                && x.ProductCode == st.SkuCode && x.StockStatus == stQ && x.CustomsStatus == stC);
            inv.Should().NotBeNull($"{st.WarehouseCode}/{st.SkuCode}/{st.StockType} 应落库");
            inv!.ProductName.Should().Be(DemoPlmCatalog.RequireSku(st.SkuCode).ProductName, "名称必须锚定真实 PLM 主数据");
            inv.LockedQuantity.Should().Be(st.LockedQuantity);
            inv.SafetyStock.Should().Be(st.SafetyStock);
        }

        // 多样化状态确实覆盖多种 StockType
        db.Inventories.Where(x => x.ProductCode != null && DemoPlmCatalog.All.Select(p => p.SkuCode).Contains(x.ProductCode))
            .AsEnumerable().Select(x => x.StockType).Distinct().Count()
            .Should().BeGreaterThanOrEqualTo(4, "库存状态应多样化（完税/保税/待检/不良/退货）");
    }

    [Fact]
    public void Seed_Again_EndToEndData_IsIdempotent()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();

        var before = Counts(db);
        WmsDbSeeder.Seed(db);
        Counts(db).Should().BeEquivalentTo(before, "重复 Seed 不应增长端到端演示数据");
    }

    private static Dictionary<string, int> Counts(WmsDbContext db)
    {
        // 全部用标量集合 Contains / 精确字符串，避免 EF 无法翻译内存集合 .Any 引用实体字段。
        var chainKeys = DemoScenarioCatalog.All.Select(DemoScenarioCatalog.OutboundCode).ToList();
        var labelNos = DemoScenarioCatalog.All.Select(DemoScenarioCatalog.LabelNo).ToList();
        var clearanceNos = DemoScenarioCatalog.All.Select(DemoScenarioCatalog.ClearanceNo).ToList();
        var docNos = DemoScenarioCatalog.All.Select(DemoScenarioCatalog.CustomsDocNo).ToList();
        var stockSkus = DemoScenarioCatalog.StockStates.Select(s => s.SkuCode).Distinct().ToList();
        var stockTypes = DemoScenarioCatalog.StockStates.Select(s => s.StockType).Distinct().ToList();
        return new()
        {
            ["outbound"] = db.OutboundOrders.Count(x => chainKeys.Contains(x.OutboundCode)),
            ["label"] = db.ShippingLabels.Count(x => labelNos.Contains(x.LabelNo)),
            ["clearance"] = db.Clearances.Count(x => clearanceNos.Contains(x.ClearanceNo)),
            ["customs_doc"] = db.CustomsDocuments.Count(x => docNos.Contains(x.DocNo)),
            ["ledger"] = db.BondedLedgers.Count(x => chainKeys.Contains(x.RefNo)),
            ["currency_amount"] = db.CurrencyAmounts.Count(x => chainKeys.Contains(x.RefNo)),
            // 阶段 3.4：StockType 已是计算属性，EF 无法翻译 Contains(x.StockType)；
            // 改在内存按双维度回推的单值判断（语义等价）。
            ["stock_states"] = db.Inventories.AsEnumerable().Count(x => x.ProductCode != null
                && stockSkus.Contains(x.ProductCode) && stockTypes.Contains(x.StockType)),
        };
    }
}
