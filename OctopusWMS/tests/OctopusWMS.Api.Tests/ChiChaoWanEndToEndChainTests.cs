using FluentAssertions;
using OctopusCommon.Seeding;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// YE-14 端到端链路校验（契约级）：研发 → 采购 → 生产 → 入库 → 销售 → 发货 → 记账。
/// 各模块是独立数据库，跨库关联只能靠契约固定 ID，因此这里校验：
/// ① 固定 ID 段互不冲突；② 业务时间线单调；③ 数量与金额在各环节闭环。
/// 各模块落库正确性由各自的种子测试覆盖（MES 生产 / WMS 出入库 / FIN 记账）。
/// </summary>
public class ChiChaoWanEndToEndChainTests
{
    [Fact]
    public void FixedIds_AcrossModules_DoNotCollide()
    {
        var ids = new List<(string Owner, long Id)>();

        ids.AddRange(DemoCompanyProfile.Products.Select(p => ("PLM.Product", DemoCompanyProfile.ProductIdFor(p.SkuCode))));
        ids.AddRange(DemoCompanyProfile.Materials.Select(m => ("PLM.Material", DemoCompanyProfile.MaterialIdFor(m.Code))));
        ids.AddRange(DemoCompanyProfile.Purchases.Select(p => ("MES.PurchaseOrder", DemoCompanyProfile.PurchaseIdFor(p.Code))));
        ids.AddRange(DemoCompanyProfile.Purchases.Select(p => ("WMS.Inbound(purchase)", DemoCompanyProfile.InboundIdFor(p.Code))));
        ids.AddRange(DemoCompanyProfile.LiSiOrders.Select(o => ("OMS.Order", DemoCompanyProfile.OrderIdFor(o.ExternalOrderNo))));
        ids.AddRange(DemoCompanyProfile.SalesOutbounds.Select(o => ("WMS.Outbound(sales)", o.Id)));
        ids.AddRange(DemoCompanyProfile.ProductionOrders.Select(w => ("MES.WorkOrder", DemoCompanyProfile.WorkOrderIdFor(w.Code))));
        ids.AddRange(DemoCompanyProfile.ProductionOrders.Select(w => ("WMS.Inbound(production)", DemoCompanyProfile.ProductionInboundIdFor(w.Code))));

        ids.Should().OnlyContain(x => x.Id > 0);
        ids.Select(x => x.Id).Should().OnlyHaveUniqueItems(
            "跨模块固定 ID 必须全局唯一，否则跨库回链会串单");
    }

    [Fact]
    public void BusinessTimeline_IsMonotonicFromPurchaseToShipment()
    {
        // 今天 2026-12-18 工单为已排产待开工：时间线用计划开工/完工校验（尚无实际起止）
        var lastDelivery = DemoCompanyProfile.Purchases
            .Where(p => p.Status == "approved")
            .Max(p => DateTime.Parse(p.ExpectedDelivery));

        foreach (var wo in DemoCompanyProfile.ProductionOrders)
        {
            wo.Status.Should().Be(DemoCompanyProfile.WorkOrderStatusScheduled);
            wo.ActualStart.Should().BeEmpty();
            wo.ActualEnd.Should().BeEmpty();
            wo.CompletedQty.Should().Be(0);

            var plannedStart = DateTime.Parse(wo.PlannedStart);
            var plannedEnd = DateTime.Parse(wo.PlannedEnd);

            plannedStart.Should().BeOnOrAfter(lastDelivery,
                $"{wo.Code} 计划开工日不能早于最后一批物料到货日");
            plannedEnd.Should().BeAfter(plannedStart);

            // 2) 计划完工 → 销售出库：出库计划日不能早于计划完工日
            var outbounds = DemoCompanyProfile.SalesOutbounds
                .Where(o => DemoCompanyProfile.LiSiOrders
                    .Any(x => x.ExternalOrderNo == o.ExternalOrderNo && x.SkuCode == wo.SkuCode))
                .ToList();

            outbounds.Should().NotBeEmpty($"{wo.Code} 的成品应有对应销售出库单");
            foreach (var ob in outbounds)
            {
                DateTime.Parse(ob.PlanDate).Should().BeOnOrAfter(plannedEnd,
                    $"{ob.Code} 计划发货日不能早于 {wo.Code} 计划完工日");
            }
        }
    }

    [Fact]
    public void FinancePeriods_CoverShipmentAndOrderDates()
    {
        // 3) 记账期间必须覆盖订单与发货所在月份，否则凭证无处落账
        var periods = DemoCompanyProfile.FinancePeriods
            .Select(p => (p.Year, p.Month)).ToHashSet();

        foreach (var order in DemoCompanyProfile.LiSiOrders)
        {
            var d = DateTime.Parse(order.OrderDate);
            periods.Should().Contain((d.Year, d.Month), $"{order.ExternalOrderNo} 下单日需有会计期间");
        }
        foreach (var ob in DemoCompanyProfile.SalesOutbounds)
        {
            var d = DateTime.Parse(ob.PlanDate);
            periods.Should().Contain((d.Year, d.Month), $"{ob.Code} 计划发货日需有会计期间");
        }
    }

    [Fact]
    public void FinanceAmounts_MatchConfirmedOrders()
    {
        // 4) 财务记账金额与订单金额一致：郭志业定制单 ¥34,000；李百诚两单合计 ¥9,700
        DemoCompanyProfile.LiSiAmount(DemoCompanyProfile.GuoOrderNo).Should().Be(34000m);
        (DemoCompanyProfile.LiSiAmount(DemoCompanyProfile.LiQcOrderNo)
         + DemoCompanyProfile.LiSiAmount(DemoCompanyProfile.LiWoOrderNo)).Should().Be(9700m);

        // 5) COGS 与标准成本卷积一致（FIN 成本结转口径）
        DemoCompanyProfile.CogsFor("MC-FRXX-LM-054-A", 500m).Should().Be(7125m);
    }

    [Fact]
    public void EveryConfirmedOrder_HasScheduledProductionAndOutbound()
    {
        // 6) 链路闭环：每张成交订单都要有"已排产生产工单（计划量覆盖订单量）→ 销售出库单"；
        //    完工入库与发货在计划完工日（2027-01 上旬）之后才发生，当前待开工/待出库状态正确
        foreach (var order in DemoCompanyProfile.LiSiOrders)
        {
            var workOrders = DemoCompanyProfile.ProductionOrders
                .Where(w => w.SkuCode == order.SkuCode && w.Status == DemoCompanyProfile.WorkOrderStatusScheduled).ToList();
            workOrders.Should().NotBeEmpty($"{order.ExternalOrderNo} 缺已排产工单");

            workOrders.Sum(w => w.PlannedQty).Should().BeGreaterThanOrEqualTo(order.Quantity);
            workOrders.Should().OnlyContain(w => w.CompletedQty == 0);

            DemoCompanyProfile.SalesOutbounds
                .Should().Contain(o => o.ExternalOrderNo == order.ExternalOrderNo,
                    $"{order.ExternalOrderNo} 缺销售出库单");
        }
    }
}
