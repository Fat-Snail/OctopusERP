using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-32 售后联动：幂等键 AfterSaleNo + 退货回补/补发扣减方向 + ledger 流水。</summary>
public class AfterSaleSyncTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;

    public AfterSaleSyncTests(WmsTestFactory factory) => _factory = factory;

    private static AfterSaleWebhook Webhook(string no, string type, long plm, decimal qty) =>
        new(no, type, "TS-RED-M", plm, qty, "WH-DE01", "CB-32 测试");

    [Fact]
    public async Task Return_ReplenishesStock_Once()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var svc = scope.ServiceProvider.GetRequiredService<AfterSaleSyncService>();
        var inv = db.Inventories.First(x => x.StockStatus == "available" && x.CustomsStatus == "duty_paid" && x.PlmProductId == 4);
        var before = inv.Quantity;
        var no = $"AS-SYNC-{Guid.NewGuid():N}";

        var (row1, created1, _) = await svc.ReceiveAsync(Webhook(no, "return", 4, 3));
        created1.Should().BeTrue();
        var (row2, created2, _) = await svc.ReceiveAsync(Webhook(no, "return", 4, 3));
        created2.Should().BeFalse("同一 AfterSaleNo 必须幂等");

        using var verify = _factory.Services.CreateScope();
        var db2 = verify.ServiceProvider.GetRequiredService<WmsDbContext>();
        db2.Inventories.First(x => x.InventoryId == inv.InventoryId).Quantity.Should().Be(before + 3);
        db2.AfterSaleSyncs.Count(x => x.AfterSaleNo == no).Should().Be(1);
        db2.BondedLedgers.Any(x => x.RefNo != null && x.RefNo.Contains(no)).Should().BeTrue("库存变动必须走 ledger 留流水");
    }

    [Fact]
    public async Task Supplement_DeductsStock()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var svc = scope.ServiceProvider.GetRequiredService<AfterSaleSyncService>();
        var inv = db.Inventories.First(x => x.StockStatus == "available" && x.CustomsStatus == "duty_paid" && x.PlmProductId == 4);
        var before = inv.Quantity;

        await svc.ReceiveAsync(Webhook($"AS-SYNC-{Guid.NewGuid():N}", "supplement", 4, 2));

        using var verify = _factory.Services.CreateScope();
        var db2 = verify.ServiceProvider.GetRequiredService<WmsDbContext>();
        db2.Inventories.First(x => x.InventoryId == inv.InventoryId).Quantity.Should().Be(before - 2);
    }

    [Fact]
    public async Task PureRefund_DoesNotTouchStock()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var svc = scope.ServiceProvider.GetRequiredService<AfterSaleSyncService>();
        var inv = db.Inventories.First(x => x.StockStatus == "available" && x.CustomsStatus == "duty_paid" && x.PlmProductId == 4);
        var before = inv.Quantity;

        var (row, _, _) = await svc.ReceiveAsync(Webhook($"AS-SYNC-{Guid.NewGuid():N}", "refund", 4, 5));
        row!.Direction.Should().Be("none");

        using var verify = _factory.Services.CreateScope();
        var db2 = verify.ServiceProvider.GetRequiredService<WmsDbContext>();
        db2.Inventories.First(x => x.InventoryId == inv.InventoryId).Quantity.Should().Be(before);
    }
}
