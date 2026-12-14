using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusCommon.Seeding;
using OctopusWMS.Api.Persistence;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 跨模块复杂度与关联校验：
/// 1. 每条端到端链路在 WMS 全功能栏目的数据都用平台订单号派生、可串联；
/// 2. 一单多 SKU 出库明细与契约 Lines 一致；
/// 3. 计费账单金额 = 计费事件逐笔之和（可追溯），RefNo 指向真实业务单号；
/// 4. RMA ↔ 质检 ↔ 退货入库 用同一 RmaNo 闭环；
/// 5. 补货建议由真实库存/在途计算，不再是硬编码样本；
/// 6. 数据权限按货主隔离，链路 A/C 货主1、链路 B 货主2。
/// </summary>
public class CrossModuleComplexityTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    public CrossModuleComplexityTests(WmsTestFactory factory) => _factory = factory;

    private WmsDbContext NewDb() => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<WmsDbContext>();

    [Fact]
    public void EveryChain_LinksAllB5Modules_ByPlatformOrderKey()
    {
        using var db = NewDb();
        foreach (var chain in DemoScenarioCatalog.All)
        {
            var key = chain.ChainKey;
            var outbound = db.OutboundOrders.FirstOrDefault(x => x.OutboundCode == DemoScenarioCatalog.OutboundCode(chain));
            outbound.Should().NotBeNull($"{key} 出库单");
            outbound!.PlatformOrderNo.Should().Be(key, "出库单必须带平台订单号");
            outbound.OwnerId.Should().Be(DemoScenarioCatalog.OwnerId(chain), "货主维度与契约一致");

            db.HeadwayShipments.Any(x => x.ShipmentNo == DemoScenarioCatalog.HeadwayNo(chain))
                .Should().BeTrue($"{key} 应有头程单");
            db.LabelingOrders.Any(x => x.LabelOrderNo == DemoScenarioCatalog.LabelOrderNo(chain))
                .Should().BeTrue($"{key} 应有贴标作业单");
            db.ChargeEvents.Any(x => x.RefNo == DemoScenarioCatalog.OutboundCode(chain) && x.FeeType == "outbound")
                .Should().BeTrue($"{key} 应有出库操作费事件且 RefNo 指向真实出库单");
            db.BillingBills.Any(x => x.BillNo == DemoScenarioCatalog.BillNo(chain))
                .Should().BeTrue($"{key} 应有账单");
            db.ReplenishmentSuggestions.Any(x => x.SuggestionNo == DemoScenarioCatalog.SuggestionNo(chain))
                .Should().BeTrue($"{key} 应有补货建议");
            db.AuditEvents.Any(x => x.TraceId == DemoScenarioCatalog.AuditTraceId(chain))
                .Should().BeTrue($"{key} 应有审计轨迹");
            db.Documents.Any(x => x.RefNo == DemoScenarioCatalog.LabelNo(chain))
                .Should().BeTrue($"{key} 面单应归档到文档中心");
        }
    }

    [Fact]
    public void MultiSkuOutbound_DetailsMatchContract_AndAreRealPlm()
    {
        using var db = NewDb();
        var mixed = DemoScenarioCatalog.Completed; // 混装链路：T恤2 + 连衣裙1
        DemoScenarioCatalog.Lines(mixed).Count.Should().BeGreaterThan(1, "完结链路应为多商品混装");

        var outbound = db.OutboundOrders.Include(x => x.Items)
            .First(x => x.OutboundCode == DemoScenarioCatalog.OutboundCode(mixed));
        outbound.Items.Should().HaveCount(DemoScenarioCatalog.Lines(mixed).Count);
        foreach (var line in DemoScenarioCatalog.Lines(mixed))
        {
            var item = outbound.Items.First(x => x.Spec == line.SkuCode);
            item.RequestedQty.Should().Be(line.Qty);
            var plm = DemoPlmCatalog.RequireSku(line.SkuCode);
            item.PlmProductId.Should().Be(plm.ProductId);
            item.ProductName.Should().Be(plm.ProductName, "出库明细名称必须锚定真实 PLM 主数据");
        }
    }

    [Fact]
    public void BillAmount_EqualsSumOfChargeEvents_AndRefsAreTraceable()
    {
        using var db = NewDb();
        foreach (var chain in DemoScenarioCatalog.All)
        {
            var bill = db.BillingBills.Include(x => x.Items)
                .FirstOrDefault(x => x.BillNo == DemoScenarioCatalog.BillNo(chain));
            bill.Should().NotBeNull($"{chain.ChainKey} 应有关联账单");
            // 账单金额 = 账单行之和（自洽）
            bill!.TotalOriginalAmount.Should().Be(bill.Items.Sum(x => x.OriginalAmount));
            // 账单行 RefNo 必须指向真实业务单号（出库单 / 头程单 / 库存键），非 storage:3 这类凭空聚合
            bill.Items.Should().OnlyContain(x =>
                x.RefNo.StartsWith("OUT-") || x.RefNo.StartsWith("HW-") || x.RefNo.StartsWith("STORAGE-"));
            // 每个账单行都能找到对应计费事件（逐笔可追溯）
            foreach (var item in bill.Items)
                db.ChargeEvents.Any(x => x.RefNo == item.RefNo && x.FeeType == item.FeeType)
                    .Should().BeTrue($"账单行 {item.RefNo} 应能追溯到计费事件");
        }
    }

    [Fact]
    public void Rma_Qc_ReturnStock_FormClosedLoop_BySameRmaNo()
    {
        using var db = NewDb();
        var detained = DemoScenarioCatalog.Detained;
        var rmaNo = DemoScenarioCatalog.RmaNo(detained);

        var rma = db.Rmas.FirstOrDefault(x => x.RmaNo == rmaNo);
        rma.Should().NotBeNull("扣关链路应有 RMA");
        rma!.AfterSaleNo.Should().Be(DemoScenarioCatalog.AfterSaleNo(detained), "RMA 应挂 OMS 售后单号");
        rma.PlatformOrderNo.Should().Be(detained.ChainKey, "RMA 应挂平台订单号");
        rma.OriginalOutboundCode.Should().Be(DemoScenarioCatalog.OutboundCode(detained), "RMA 应挂原出库单");
        rma.Status.Should().Be("received");
        rma.InboundCode.Should().Be(DemoScenarioCatalog.InboundNo(detained), "RMA 应指向真实退货入库单");

        var qc = db.QcOrders.FirstOrDefault(x => x.RmaNo == rmaNo);
        qc.Should().NotBeNull("RMA 应触发质检单，且 RmaNo 完全一致（不再位数断裂）");

        var inbound = db.InboundOrders.FirstOrDefault(x => x.InboundCode == rma.InboundCode);
        inbound.Should().NotBeNull();
        inbound!.InboundType.Should().Be("return");
        db.Inventories.Any(x => x.WarehouseId == rma.WarehouseId
            && x.ProductCode == rma.SkuCode && x.StockStatus == "return")
            .Should().BeTrue("退货入库应过账到 return 库存（非可售）");
    }

    [Fact]
    public void Replenishment_UsesRealStock_NotHardcoded()
    {
        using var db = NewDb();
        foreach (var chain in DemoScenarioCatalog.All)
        {
            var rpl = db.ReplenishmentSuggestions.First(x => x.SuggestionNo == DemoScenarioCatalog.SuggestionNo(chain));
            var target = db.Warehouses.First(x => x.WarehouseCode == DemoScenarioCatalog.WarehouseCode(chain));
            var realAvailable = db.Inventories.Where(x => x.WarehouseId == target.WarehouseId
                    && x.ProductCode == chain.SkuCode && (x.StockStatus == "available" && x.CustomsStatus == "duty_paid" || x.StockStatus == "available" && x.CustomsStatus == "bonded"))
                .Sum(x => x.Quantity - x.LockedQuantity);
            rpl.AvailableQty.Should().Be(realAvailable, "补货建议的可售量必须取真实库存，非硬编码 12");
            // 公式自洽：建议量 = max(0, 日均销量*提前期 + 安全库存 - 可售 - 在途)
            var expected = Math.Max(0, Math.Round(
                rpl.AvgDailySales * rpl.LeadTimeDays + rpl.SafetyStock - rpl.AvailableQty - rpl.InTransitQty, 2));
            rpl.SuggestedQty.Should().Be(expected, "建议量必须由公式对真实库存计算");
        }
    }

    [Fact]
    public void OwnersAreDiversified_ByChain()
    {
        using var db = NewDb();
        db.OutboundOrders.Where(x => x.PlatformOrderNo != null && x.PlatformOrderNo.StartsWith("CB-"))
            .Select(x => x.OwnerId).Distinct().Count()
            .Should().BeGreaterThanOrEqualTo(2, "链路 A/C 货主1、链路 B 货主2，数据权限维度应多样化");
        db.UserScopes.Should().HaveCountGreaterThanOrEqualTo(2, "应配置多货主数据隔离范围");
    }
}
