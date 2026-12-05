using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusCommon.Seeding;
using OctopusOMS.Api.Persistence;

namespace OctopusOMS.Api.Tests;

/// <summary>
/// 端到端场景（OMS 侧）：订单按契约落库、状态多样化、SKU 锚定真实 PLM 商品、
/// 售后单与 FIN 凭证号串联；重复 Seed 幂等。
/// </summary>
public class EndToEndScenarioTests : IClassFixture<OmsTestFactory>
{
    private readonly OmsTestFactory _factory;

    public EndToEndScenarioTests(OmsTestFactory factory) => _factory = factory;

    [Fact]
    public void EveryScenarioChain_HasOrderLinkedToRealPlmSku()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();

        foreach (var chain in DemoScenarioCatalog.All)
        {
            var order = db.Orders.Include(x => x.Items).FirstOrDefault(x => x.ExternalOrderNo == chain.ChainKey);
            order.Should().NotBeNull($"{chain.ChainKey} 应有端到端订单");
            order!.Status.Should().Be(chain.OrderStatus);
            order.PlatformOrderNo.Should().Be(chain.ChainKey);
            order.DestinationCountry.Should().Be(chain.DestinationCountry);
            order.TrackingNo.Should().Be(DemoScenarioCatalog.TrackingNo(chain));

            var item = order.Items.Single();
            item.ChannelSkuCode.Should().Be(chain.SkuCode);
            // TS-RED-M → PLM 4（纯棉圆领 T 恤）；DR-WHT-S → PLM 5（法式碎花连衣裙）
            item.PlmProductId.Should().Be(chain.SkuCode == "TS-RED-M" ? 4 : 5);
            item.ProductName.Should().Be(chain.SkuCode == "TS-RED-M" ? "纯棉圆领 T 恤" : "法式碎花连衣裙");

            db.SkuMappings.Any(x => x.ChannelSkuCode == chain.SkuCode && x.PlmProductId == item.PlmProductId)
                .Should().BeTrue("订单 SKU 必须能在渠道映射中找到真实 PLM 锚点");
        }
    }

    [Fact]
    public void DetainedChain_AfterSale_LinksFinanceVoucher()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var detained = DemoScenarioCatalog.Detained;

        var afterSale = db.AfterSales.FirstOrDefault(x => x.AfterSaleNo == DemoScenarioCatalog.AfterSaleNo(detained));
        afterSale.Should().NotBeNull("扣关链路应有退款售后单");
        afterSale!.Status.Should().Be("completed");
        afterSale.FinanceVoucherNo.Should().Be(detained.FinVoucherNo, "售后单应登记 FIN 红冲凭证号");

        var order = db.Orders.First(x => x.ExternalOrderNo == detained.ChainKey);
        afterSale.OrderId.Should().Be(order.OrderId, "售后单必须挂到对应订单");
    }

    [Fact]
    public void OrderStates_AreDiversified()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();

        var allKeys = DemoScenarioCatalog.All.Select(x => x.ChainKey)
            .Concat(DemoScenarioCatalog.ExtraOrderStates.Select(x => x.ChainKey)).ToList();
        var statuses = db.Orders.Where(x => allKeys.Contains(x.ExternalOrderNo))
            .Select(x => x.Status).Distinct().ToList();

        statuses.Should().Contain("completed");
        statuses.Should().Contain("refunded");
        statuses.Should().Contain("shipped");
        statuses.Should().Contain("paid");
        statuses.Should().Contain("risk_hold");
        statuses.Should().Contain("presale");
        statuses.Should().Contain("cancelled");
        statuses.Count.Should().BeGreaterThanOrEqualTo(7, "订单状态应多样化以覆盖不同分支");
    }

    [Fact]
    public void Seed_Again_EndToEndData_IsIdempotent()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();

        var before = (Orders: db.Orders.Count(), AfterSales: db.AfterSales.Count());
        OmsDbSeeder.Seed(db);
        (db.Orders.Count(), db.AfterSales.Count()).Should().Be(before);
    }
}
