using FluentAssertions;
using OctopusOMS.Api.Persistence;
using OctopusOMS.Api.Services;

namespace OctopusOMS.Api.Tests;

/// <summary>
/// YE-28 履约聚合：按订单行 SKU 聚合 WMS 齐套 + MES 排产，任一系统不可达降级。
/// </summary>
public class FulfillmentEnrichmentServiceTests
{
    private sealed class FakeUpstream(
        Func<string, decimal, KittingBrief> kitting,
        Func<string, ScheduleBrief> schedule) : IFulfillmentUpstreamClient
    {
        public Task<KittingBrief> GetKittingAsync(string sku, decimal qty, CancellationToken ct = default)
            => Task.FromResult(kitting(sku, qty));
        public Task<ScheduleBrief> GetScheduleAsync(string sku, CancellationToken ct = default)
            => Task.FromResult(schedule(sku));
    }

    private static OmsOrder Order(params (string sku, decimal qty)[] items)
    {
        var order = new OmsOrder { OrderId = 1, ExternalOrderNo = "E2E-LS-001" };
        foreach (var (sku, qty) in items)
            order.Items.Add(new OmsOrderItem { ChannelSkuCode = sku, ProductName = sku, Quantity = qty });
        return order;
    }

    private static KittingBrief Kit(bool ok, decimal rate, bool complete, params ShortageBrief[] shortages) =>
        new(ok, rate, complete, 3, complete ? 3 : 2, shortages, ok ? null : "上游不可达");

    private static ScheduleBrief Sched(bool ok, DateTime? start, DateTime? end) =>
        new(ok, start.HasValue, start, end, ok ? "scheduled" : null, ok ? 1 : 0, ok ? null : "上游不可达");

    [Fact]
    public async Task Build_AggregatesKittingAndSchedulePerLine()
    {
        var upstream = new FakeUpstream(
            (sku, qty) => Kit(true, 1m, true),
            sku => Sched(true, new DateTime(2027, 1, 5), new DateTime(2027, 1, 20)));
        var result = await new FulfillmentEnrichmentService(upstream)
            .BuildAsync(Order(("SKU-A", 10), ("SKU-B", 5)));

        result.Lines.Should().HaveCount(2);
        result.Lines.Should().OnlyContain(l => l.Kitting.Ok && l.Schedule.Ok);
        result.Overall.AllComplete.Should().BeTrue();
        result.Lines[0].Kitting.Shortages.Should().BeEmpty();
        result.Overall.EarliestStart.Should().Be(new DateTime(2027, 1, 5));
        result.Overall.LatestEnd.Should().Be(new DateTime(2027, 1, 20));
    }

    [Fact]
    public async Task Build_AnyShortage_IsFlagged()
    {
        var shortage = new ShortageBrief("MAT-EY-003", "贴纸", "张", 1010, 600, 410);
        var upstream = new FakeUpstream(
            (sku, qty) => Kit(true, 0.67m, false, shortage),
            sku => Sched(true, new DateTime(2027, 1, 5), null));

        var result = await new FulfillmentEnrichmentService(upstream).BuildAsync(Order(("SKU-A", 500)));

        result.Overall.AnyShortage.Should().BeTrue();
        result.Overall.AllComplete.Should().BeFalse();
        result.Lines[0].Kitting.Shortages.Should().ContainSingle(s => s.Shortage == 410);
    }

    [Fact]
    public async Task Build_NoBomLine_IsNotAllComplete()
    {
        // 无 BOM 的 SKU（totalLines=0）：齐套率 0% 但不能判「全部齐套」
        var noBom = new KittingBrief(true, 0m, false, 0, 0, [], null);
        var upstream = new FakeUpstream(
            (sku, qty) => noBom,
            sku => Sched(true, null, null));

        var result = await new FulfillmentEnrichmentService(upstream).BuildAsync(Order(("SP-TL-604-1BAT", 1)));

        result.Overall.AllComplete.Should().BeFalse();
        result.Overall.AnyShortage.Should().BeFalse();
        result.Overall.NoBomCount.Should().Be(1);
    }

    [Fact]
    public async Task Build_UpstreamFailure_DegradesWithoutThrowing()
    {
        var called = 0;
        var upstream = new FakeUpstream(
            (sku, qty) => { Interlocked.Increment(ref called); return Kit(false, 0m, false); },
            sku => Sched(false, null, null));
        var order = Order(("SKU-A", 1));
        // 加一行赠品：不应参与聚合
        order.Items.Add(new OmsOrderItem { ChannelSkuCode = "GIFT", ProductName = "赠品", Quantity = 1, IsGift = true });

        var result = await new FulfillmentEnrichmentService(upstream).BuildAsync(order);
        result.Lines.Should().HaveCount(1); // 赠品被排除
        result.Overall.DegradedCount.Should().Be(1);
        result.Overall.AllComplete.Should().BeFalse();
        result.Overall.EarliestStart.Should().BeNull();
        called.Should().Be(1);
    }

    [Fact]
    public async Task Build_PartialDegrade_StillAggregatesHealthyLines()
    {
        var upstream = new FakeUpstream(
            (sku, qty) => sku == "OK" ? Kit(true, 1m, true) : Kit(false, 0m, false),
            sku => sku == "OK" ? Sched(true, new DateTime(2027, 2, 1), new DateTime(2027, 2, 10)) : Sched(false, null, null));

        var result = await new FulfillmentEnrichmentService(upstream)
            .BuildAsync(Order(("OK", 1), ("BAD", 1)));

        result.Overall.DegradedCount.Should().Be(1);
        result.Overall.AllComplete.Should().BeTrue(); // 仅健康行参与齐套判定
        result.Overall.EarliestStart.Should().Be(new DateTime(2027, 2, 1));
    }
}
