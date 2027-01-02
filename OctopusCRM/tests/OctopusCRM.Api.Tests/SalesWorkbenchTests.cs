using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Tests;

/// <summary>
/// YE-30 销售流程看板：五步流程聚合、异常与跳转链接、上游降级、以及服务端数据范围
/// （业务员只把自己的 UserId 传给 OMS 过滤；管理员不传 = 全量；未知用户返回空看板）。
/// </summary>
public class SalesWorkbenchTests : IClassFixture<CrmTestFactory>
{
    private readonly CrmTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public SalesWorkbenchTests(CrmTestFactory factory) => _factory = factory;

    // ── Fake 上游：模拟 OMS 订单 / WMS 齐套 / MES 排产 / WMS 出库 ──────────
    private sealed class FakeUpstream : ISalesWorkbenchUpstream
    {
        public long? LastCreatedBy;
        public WorkbenchUpstreamOrder[] Orders = [];
        public SalesWorkbenchKitting Kitting = new(true, 1m, true, 3, 3, [], null);
        public SalesWorkbenchSchedule Schedule = new(true, true,
            new DateTime(2026, 12, 28), new DateTime(2027, 1, 15), "scheduled", 1,
            [new SalesWorkbenchWorkOrder("WO-EY-001", "易潮玩一号车间", "scheduled", 500, 0,
                new DateTime(2026, 12, 28), new DateTime(2027, 1, 15), null, null)], null);
        public SalesWorkbenchOutbound Outbound = new(true, "OUT-LS-001", "pending", null, null);
        public long? LastPaymentSalesRepId;
        public SalesWorkbenchPayments Payments = new(true, new DateTime(2026, 12, 18),
            30000m, 1, [new SalesWorkbenchDeposit("RCP-LS-001", "AR-LS-001", "淘乐乐淘宝店铺 / 郭志业", 30000m, new DateTime(2026, 12, 16))],
            9700m, 1, [new SalesWorkbenchSettledInvoice("AR-LS-003", "福州天成超市 / 李百诚", 9700m, new DateTime(2026, 12, 1))],
            4000m, 1, [new SalesWorkbenchOpenInvoice("AR-LS-001", "淘乐乐淘宝店铺 / 郭志业", 34000m, 30000m, 4000m, new DateTime(2027, 1, 20), "partial")],
            [
                new SalesWorkbenchWindow("month", "本月", new DateTime(2026, 12, 1), new DateTime(2027, 1, 1), 43700m, 2, 39700m),
                new SalesWorkbenchWindow("quarter", "本季度", new DateTime(2026, 10, 1), new DateTime(2027, 1, 1), 43700m, 2, 39700m),
                new SalesWorkbenchWindow("halfyear", "半年", new DateTime(2026, 7, 1), new DateTime(2027, 1, 1), 43700m, 2, 39700m),
                new SalesWorkbenchWindow("lastyear", "上年", new DateTime(2025, 1, 1), new DateTime(2026, 1, 1), 0m, 0, 0m),
            ], null);

        public Task<SalesWorkbenchPayments> GetPaymentMovementAsync(long? salesRepId, CancellationToken ct = default)
        {
            LastPaymentSalesRepId = salesRepId;
            return Task.FromResult(Payments);
        }

        public Task<(IReadOnlyList<WorkbenchUpstreamOrder> Orders, string? Error)> GetOrdersAsync(long? createdBy, CancellationToken ct = default)
        {
            LastCreatedBy = createdBy;
            return Task.FromResult<(IReadOnlyList<WorkbenchUpstreamOrder>, string?)>((Orders, null));
        }
        public Task<SalesWorkbenchKitting> GetKittingAsync(string skuCode, decimal quantity, CancellationToken ct = default)
            => Task.FromResult(Kitting);
        public Task<SalesWorkbenchSchedule> GetScheduleAsync(string skuCode, CancellationToken ct = default)
            => Task.FromResult(Schedule);
        public Task<SalesWorkbenchOutbound> GetOutboundAsync(string externalOrderNo, CancellationToken ct = default)
            => Task.FromResult(Outbound);
    }

    private static WorkbenchUpstreamOrder GuoOrder() => new(
        9601, "OMS-EY-LS-CUSTOM-001", "EY-LS-CUSTOM-001", "淘乐乐淘宝店铺 / 郭志业", "paid",
        new DateTime(2026, 12, 16), 34000m, 34000m, "CNY",
        [new WorkbenchUpstreamItem("MC-FRXX-LM-054-A", "鸣潮·凡人联名盲盒", 500m)]);

    private static IConfiguration LinksConfig() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["WebLinks:WmsWebUrl"] = "http://localhost:5177",
            ["WebLinks:MesWebUrl"] = "http://localhost:5178",
            ["WebLinks:OmsWebUrl"] = "http://localhost:5183",
        }).Build();

    [Fact]
    public async Task Build_ScheduledOrder_BrowsablePipelineAndJumpLinks()
    {
        var fake = new FakeUpstream { Orders = [GuoOrder()] };
        var svc = new SalesWorkbenchService(fake, LinksConfig());

        var view = await svc.BuildAsync(3);

        view.Orders.Should().ContainSingle();
        var order = view.Orders[0];
        order.CustomerName.Should().Be("淘乐乐淘宝店铺 / 郭志业");
        order.Lines.Should().ContainSingle(l => l.SkuCode == "MC-FRXX-LM-054-A" && l.Quantity == 500m);

        order.Stages.Select(s => s.Key).Should().Equal("order", "kitting", "schedule", "production", "outbound");
        order.Stages.Single(s => s.Key == "order").State.Should().Be("done");
        order.Stages.Single(s => s.Key == "kitting").State.Should().Be("done");
        order.Stages.Single(s => s.Key == "kitting").Text.Should().Contain("3/3");
        var schedule = order.Stages.Single(s => s.Key == "schedule");
        schedule.State.Should().Be("done");
        schedule.Text.Should().Contain("已排产待开工").And.Contain("12-28").And.Contain("01-15");
        // 已排产但未到开工日：生产阶段为待开始，不再是「已完成」
        var production = order.Stages.Single(s => s.Key == "production");
        production.State.Should().Be("pending");
        production.Text.Should().Contain("待开工").And.Contain("0/500");
        order.Stages.Single(s => s.Key == "outbound").State.Should().Be("pending");

        order.Anomalies.Should().BeEmpty();
        order.Links.Should().Contain(l => l.System == "MES" && l.Url == "http://localhost:5178/workorder?keyword=WO-EY-001");
        order.Links.Should().Contain(l => l.System == "WMS" && l.Url == "http://localhost:5177/outbound?keyword=OUT-LS-001");
        order.Links.Should().Contain(l => l.System == "OMS" && l.Url == "http://localhost:5183/orders?keyword=EY-LS-CUSTOM-001");

        view.Summary.OrderCount.Should().Be(1);
        view.Summary.KitCompleteCount.Should().Be(1);
        view.Summary.ScheduledCount.Should().Be(1);
        view.Summary.AnomalyCount.Should().Be(0);
        view.Summary.DegradedCount.Should().Be(0);
        view.Summary.TotalAmount.Should().Be(34000m);
    }

    [Fact]
    public async Task Build_Shortage_FlagsErrorAndLinksToWmsInventory()
    {
        var fake = new FakeUpstream
        {
            Orders = [GuoOrder()],
            Kitting = new(true, 2m / 3m, false, 2, 3,
                [new SalesWorkbenchShortage("MAT-EY-002", "鸣潮联名彩盒", "个", 1010m, 800m, 210m)], null),
        };
        var svc = new SalesWorkbenchService(fake, LinksConfig());

        var view = await svc.BuildAsync(3);

        var order = view.Orders[0];
        order.Stages.Single(s => s.Key == "kitting").State.Should().Be("error");
        var anomaly = order.Anomalies.Should().ContainSingle(a => a.Code == "shortage").Subject;
        anomaly.Level.Should().Be("error");
        anomaly.Message.Should().Contain("MAT-EY-002").And.Contain("210");
        anomaly.LinkUrl.Should().Be("http://localhost:5177/inventory?keyword=MAT-EY-002");
        view.Summary.KitCompleteCount.Should().Be(0);
        view.Summary.AnomalyCount.Should().Be(1);
    }

    [Fact]
    public async Task Build_NoBom_ShowsPendingAndWarnAnomaly()
    {
        var fake = new FakeUpstream
        {
            Orders = [GuoOrder()],
            Kitting = new(true, 0m, false, 0, 0, [], null),
        };
        var view = await new SalesWorkbenchService(fake, LinksConfig()).BuildAsync(3);

        var order = view.Orders[0];
        var stage = order.Stages.Single(s => s.Key == "kitting");
        stage.State.Should().Be("pending");
        stage.Text.Should().Contain("未定义 BOM");
        order.Anomalies.Should().ContainSingle(a => a.Code == "no_bom" && a.Level == "warn");
        view.Summary.KitCompleteCount.Should().Be(0);
    }

    [Fact]
    public async Task Build_UpstreamDown_DegradesBlocksWithoutThrowing()
    {
        var fake = new FakeUpstream
        {
            Orders = [GuoOrder()],
            Kitting = new(false, 0m, false, 0, 0, [], "WMS HTTP 503"),
            Schedule = new(false, false, null, null, null, 0, [], "MES HTTP 500"),
        };
        var svc = new SalesWorkbenchService(fake, LinksConfig());

        var view = await svc.BuildAsync(3);

        var order = view.Orders[0];
        order.Stages.Single(s => s.Key == "kitting").State.Should().Be("warn");
        order.Stages.Single(s => s.Key == "schedule").State.Should().Be("warn");
        order.Anomalies.Should().Contain(a => a.Code == "kitting_down" && a.Level == "warn" && a.LinkUrl!.Contains("/inventory"));
        order.Anomalies.Should().Contain(a => a.Code == "schedule_down" && a.Level == "warn" && a.LinkUrl!.Contains("/workorder?keyword="));
        view.Summary.DegradedCount.Should().Be(2);
        view.Summary.AnomalyCount.Should().Be(0);
    }

    [Fact]
    public async Task Build_NotScheduled_FlagsErrorAndLinksToSchedulingBoard()
    {
        var fake = new FakeUpstream
        {
            Orders = [GuoOrder()],
            Schedule = new(true, false, null, null, null, 0, [], null),
        };
        var svc = new SalesWorkbenchService(fake, LinksConfig());

        var view = await svc.BuildAsync(3);

        var order = view.Orders[0];
        order.Stages.Single(s => s.Key == "schedule").State.Should().Be("error");
        order.Stages.Single(s => s.Key == "production").Text.Should().Be("待排产");
        var anomaly = order.Anomalies.Should().ContainSingle(a => a.Code == "not_scheduled").Subject;
        anomaly.LinkUrl.Should().Be("http://localhost:5178/scheduling");
        view.Summary.ScheduledCount.Should().Be(0);
    }

    [Fact]
    public async Task Endpoint_Anonymous_Returns401()
    {
        using var client = _factory.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/sales-workbench");
        req.Headers.Add("X-Test-Anonymous", "1");
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Endpoint_SalesUser_ScopesOrdersByOwnUserId_AdminSeesAll()
    {
        var salesFake = new FakeUpstream { Orders = [GuoOrder()] };
        using var factory = _factory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(s =>
            {
                s.RemoveAll<ISalesWorkbenchUpstream>();
                s.AddSingleton<ISalesWorkbenchUpstream>(salesFake);
            });
        });
        using var client = factory.CreateClient();

        // 李四（UserId=3，非 admin 角色）：createdBy 必须传 3（仅本人订单）
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/sales-workbench");
        req.Headers.Add("X-Test-UserId", "3");
        req.Headers.Add("X-Test-Role", "common");
        var doc = await (await client.SendAsync(req)).Content.ReadFromJsonAsync<JsonDocument>();
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("scopeAll").GetBoolean().Should().BeFalse();
        data.GetProperty("scopeUserId").GetInt64().Should().Be(3);
        data.GetProperty("orders").GetArrayLength().Should().Be(1);
        salesFake.LastCreatedBy.Should().Be(3);

        // admin（UserId=1，admin 角色）：createdBy=null（全量）
        var adminReq = new HttpRequestMessage(HttpMethod.Get, "/api/sales-workbench");
        var adminDoc = await (await client.SendAsync(adminReq)).Content.ReadFromJsonAsync<JsonDocument>();
        adminDoc!.RootElement.GetProperty("data").GetProperty("scopeAll").GetBoolean().Should().BeTrue();
        salesFake.LastCreatedBy.Should().BeNull();
    }

    [Fact]
    public async Task Build_IncludesPaymentMovement_DepositSettledOutstandingAndWindows()
    {
        var fake = new FakeUpstream { Orders = [GuoOrder()] };
        var svc = new SalesWorkbenchService(fake, LinksConfig());

        var view = await svc.BuildAsync(3);

        view.Payments.Ok.Should().BeTrue();
        view.Payments.DepositAmount.Should().Be(30000m);
        view.Payments.DepositCount.Should().Be(1);
        view.Payments.Deposits.Should().ContainSingle(d => d.ReceiptNo == "RCP-LS-001" && d.InvoiceNo == "AR-LS-001");
        view.Payments.SettledAmount.Should().Be(9700m);
        view.Payments.SettledCount.Should().Be(1);
        view.Payments.SettledInvoices.Should().ContainSingle(s => s.InvoiceNo == "AR-LS-003");
        view.Payments.OutstandingAmount.Should().Be(4000m);
        view.Payments.OutstandingCount.Should().Be(1);
        view.Payments.OpenInvoices.Should().ContainSingle(o => o.InvoiceNo == "AR-LS-001" && o.Outstanding == 4000m);
        view.Payments.Windows.Select(w => w.Key).Should().Equal("month", "quarter", "halfyear", "lastyear");
        view.Payments.Windows.Select(w => w.Label).Should().Equal("本月", "本季度", "半年", "上年");
        view.Payments.Windows[0].DealAmount.Should().Be(43700m);
        view.Payments.Windows[0].DealCount.Should().Be(2);
        view.Payments.Windows[0].ReceivedAmount.Should().Be(39700m);
        view.Payments.Windows[3].DealAmount.Should().Be(0m);
        view.Payments.Windows[3].DealCount.Should().Be(0);
        view.Orders.Should().ContainSingle();
        view.Summary.DegradedCount.Should().Be(0);
        fake.LastPaymentSalesRepId.Should().Be(3);
    }

    [Fact]
    public async Task Build_FinDown_DegradesPaymentSectionOnly()
    {
        var fake = new FakeUpstream
        {
            Orders = [GuoOrder()],
            Payments = SalesWorkbenchPayments.Down("FIN 超时"),
        };
        var svc = new SalesWorkbenchService(fake, LinksConfig());

        var view = await svc.BuildAsync(3);

        view.Payments.Ok.Should().BeFalse();
        view.Payments.Error.Should().Be("FIN 超时");
        view.Payments.Windows.Should().BeEmpty();
        view.Payments.DepositAmount.Should().Be(0m);
        // 订单履约区块不受影响
        view.Orders.Should().ContainSingle();
        view.Orders[0].Stages.Should().HaveCount(5);
        view.Summary.DegradedCount.Should().Be(1);
        view.Summary.AnomalyCount.Should().Be(0);
    }

    [Fact]
    public async Task Endpoint_ScopesPaymentMovement_SalesUserOwnId_AdminAll()
    {
        var paymentFake = new FakeUpstream { Orders = [GuoOrder()] };
        using var factory = _factory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(s =>
            {
                s.RemoveAll<ISalesWorkbenchUpstream>();
                s.AddSingleton<ISalesWorkbenchUpstream>(paymentFake);
            });
        });
        using var client = factory.CreateClient();

        var sales = new HttpRequestMessage(HttpMethod.Get, "/api/sales-workbench");
        sales.Headers.Add("X-Test-UserId", "3");
        sales.Headers.Add("X-Test-Role", "common");
        var salesDoc = await (await client.SendAsync(sales)).Content.ReadFromJsonAsync<JsonDocument>();
        paymentFake.LastPaymentSalesRepId.Should().Be(3);
        var p = salesDoc!.RootElement.GetProperty("data").GetProperty("payments");
        p.GetProperty("ok").GetBoolean().Should().BeTrue();
        p.GetProperty("depositAmount").GetDecimal().Should().Be(30000m);
        p.GetProperty("depositCount").GetInt32().Should().Be(1);
        p.GetProperty("settledAmount").GetDecimal().Should().Be(9700m);
        p.GetProperty("outstandingAmount").GetDecimal().Should().Be(4000m);
        p.GetProperty("windows").GetArrayLength().Should().Be(4);
        p.GetProperty("windows")[0].GetProperty("label").GetString().Should().Be("本月");
        p.GetProperty("windows")[0].GetProperty("dealAmount").GetDecimal().Should().Be(43700m);
        p.GetProperty("windows")[3].GetProperty("dealAmount").GetDecimal().Should().Be(0m);

        // admin（UserId=1）：salesRepId=null → FIN 返回全量
        var admin = new HttpRequestMessage(HttpMethod.Get, "/api/sales-workbench");
        await client.SendAsync(admin);
        paymentFake.LastPaymentSalesRepId.Should().BeNull();
    }
}
