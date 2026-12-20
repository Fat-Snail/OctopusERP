using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

public class InventoryCostingTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task WeightedAverage_IsRolledOnInbound_AndUsedForOutboundLedger()
    {
        using var factory = new WmsTestFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var inv = new WmsInventory
        {
            WarehouseId = 3, ProductName = $"成本测试-{Guid.NewGuid():N}",
            ProductCode = $"COST-{Guid.NewGuid():N}", Unit = "件",
            StockStatus = StockStatuses.Available, CustomsStatus = CustomsStatuses.None,
            StockDimensionsPinned = true, Quantity = 0, UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.Add(inv);
        await db.SaveChangesAsync();
        var ledger = new StockLedgerService(db);

        await ledger.AdjustAsync(inv, 10m, "INBOUND", "T-COST-1", "in", unitCost: 100m);
        await ledger.AdjustAsync(inv, 10m, "INBOUND", "T-COST-2", "in", unitCost: 120m);
        await ledger.AdjustAsync(inv, -5m, "OUTBOUND", "T-COST-3", "out");
        await db.SaveChangesAsync();

        inv.Quantity.Should().Be(15m);
        inv.AverageCost.Should().Be(110m);
        var rows = await db.BondedLedgers.Where(x => x.InventoryId == inv.InventoryId)
            .OrderBy(x => x.LedgerId).ToListAsync();
        rows.Select(x => x.UnitCost).Should().Equal(100m, 120m, 110m);
        rows.Select(x => x.Amount).Should().Equal(1000m, 1200m, -550m);
    }

    [Fact]
    public async Task Shipping_AccumulatesAverageCost_AndQueuesFinCogsPosting()
    {
        using var factory = new WmsTestFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var productName = $"COGS商品-{Guid.NewGuid():N}";
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            db.Inventories.Add(new WmsInventory
            {
                WarehouseId = 1, PlmProductId = 777, ProductName = productName, ProductCode = "COGS-TEST",
                StockStatus = StockStatuses.Available, CustomsStatus = CustomsStatuses.DutyPaid,
                StockDimensionsPinned = true, Quantity = 10m, LockedQuantity = 0,
                AverageCost = 12.5m, UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var created = await client.PostAsJsonAsync("/api/outbound", new
        {
            warehouseId = 1L, outboundType = "sales", recipient = "成本验收",
            items = new[] { new { plmProductId = 777L, productName, requestedQty = 2m } },
        });
        var createdDoc = await created.Content.ReadFromJsonAsync<JsonDocument>(Json);
        createdDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, createdDoc.RootElement.ToString());
        var outboundId = createdDoc.RootElement.GetProperty("data").GetProperty("outboundId").GetInt64();

        var ship = await client.PutAsync($"/api/outbound/{outboundId}/ship", null);
        var shipDoc = await ship.Content.ReadFromJsonAsync<JsonDocument>(Json);
        shipDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, shipDoc.RootElement.ToString());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var outbound = await db.OutboundOrders.SingleAsync(x => x.OutboundId == outboundId);
            var msg = await db.OutboxMessages.SingleAsync(x => x.Path == "/api/webhook/wms-cogs" && x.PayloadJson.Contains(outbound.OutboundCode));
            msg.Status.Should().Be("delivered");
            using var payload = JsonDocument.Parse(msg.PayloadJson);
            payload.RootElement.GetProperty("amount").GetDecimal().Should().Be(25m);
            var inv = await db.Inventories.SingleAsync(x => x.PlmProductId == 777 && x.WarehouseId == 1);
            inv.Quantity.Should().Be(8m);
            inv.AverageCost.Should().Be(12.5m, "出库不改变移动加权平均单价");
        }
    }

    [Fact]
    public async Task MoveAndTransfer_CarryAverageCost_WithoutChangingQuantity()
    {
        using var factory = new WmsTestFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var movement = scope.ServiceProvider.GetRequiredService<MovementService>();
        var sourceLocation = await db.Locations.FirstAsync(x => x.WarehouseId == 1 && !x.IsLocked);
        var targetLocation = await db.Locations.FirstAsync(x => x.WarehouseId == 1 && !x.IsLocked && x.LocationId != sourceLocation.LocationId);

        var forMove = new WmsInventory
        {
            WarehouseId = 1, LocationId = sourceLocation.LocationId, PlmProductId = 88001,
            ProductName = $"移库成本-{Guid.NewGuid():N}", Unit = "件",
            StockStatus = StockStatuses.Available, CustomsStatus = CustomsStatuses.DutyPaid,
            StockDimensionsPinned = true, Quantity = 10m, AverageCost = 110m, UpdatedAt = DateTime.UtcNow,
        };
        var forTransfer = new WmsInventory
        {
            WarehouseId = 3, PlmProductId = 88002, ProductName = $"调拨成本-{Guid.NewGuid():N}", Unit = "件",
            StockStatus = StockStatuses.Available, CustomsStatus = CustomsStatuses.DutyPaid,
            StockDimensionsPinned = true, Quantity = 20m, AverageCost = 100m, UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.AddRange(forMove, forTransfer);
        await db.SaveChangesAsync();

        var (moved, moveError) = await movement.MoveAsync(forMove.InventoryId, targetLocation.LocationId, 4m);
        moveError.Should().BeNull();
        moved!.Quantity.Should().Be(4m, "目标库存不能再预置数量后重复增加");
        moved.AverageCost.Should().Be(110m);
        (await db.Inventories.FindAsync(forMove.InventoryId))!.Quantity.Should().Be(6m);

        var transfer = await movement.CreateTransferAsync(3, 1, 88002, forTransfer.ProductName, 8m, 1, null, "duty_paid");
        (await movement.ShipTransferAsync(transfer.TransferId)).error.Should().BeNull();
        var shipped = await db.Transfers.FindAsync(transfer.TransferId);
        shipped!.UnitCost.Should().Be(100m);
        (await movement.ReceiveTransferAsync(transfer.TransferId)).error.Should().BeNull();
        var received = await db.Inventories.SingleAsync(x => x.WarehouseId == 1 && x.PlmProductId == 88002);
        received.Quantity.Should().Be(8m);
        received.AverageCost.Should().Be(100m);
        (await db.Inventories.FindAsync(forTransfer.InventoryId))!.Quantity.Should().Be(12m);
    }

    [Fact]
    public async Task RmaReceipt_RestoresInventoryCost_AndQueuesCogsReversal()
    {
        using var factory = new WmsTestFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var productName = $"退货成本商品-{Guid.NewGuid():N}";
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            db.Inventories.Add(new WmsInventory
            {
                WarehouseId = 1, PlmProductId = 778, ProductName = productName, ProductCode = "RETURN-COST-TEST",
                StockStatus = StockStatuses.Available, CustomsStatus = CustomsStatuses.DutyPaid,
                StockDimensionsPinned = true, Quantity = 10m, AverageCost = 12.5m, UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var created = await client.PostAsJsonAsync("/api/outbound", new
        {
            warehouseId = 1L, outboundType = "sales", recipient = "退货成本验收",
            items = new[] { new { plmProductId = 778L, productName, requestedQty = 2m } },
        });
        var outboundId = (await created.Content.ReadFromJsonAsync<JsonDocument>(Json))!
            .RootElement.GetProperty("data").GetProperty("outboundId").GetInt64();
        await client.PutAsync($"/api/outbound/{outboundId}/ship", null);

        long rmaId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var outbound = await db.OutboundOrders.SingleAsync(x => x.OutboundId == outboundId);
            var rma = new WmsRma
            {
                RmaNo = $"RMA-COST-{Guid.NewGuid():N}"[..24], WarehouseId = 1, PlmProductId = 778,
                ProductName = productName, SkuCode = "RETURN-COST-TEST", Quantity = 1m, Reason = "质量退货",
                OriginalOutboundCode = outbound.OutboundCode, ReturnMode = "local_return", Status = "receiving",
                CreatedAt = DateTime.UtcNow,
            };
            db.Rmas.Add(rma);
            await db.SaveChangesAsync();
            rmaId = rma.RmaId;
        }
        using (var scope = factory.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<RmaService>();
            var (rma, error) = await service.ReceiveAsync(rmaId);
            error.Should().BeNull();
            rma!.Status.Should().Be("received");

            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var ret = await db.Inventories.SingleAsync(x => x.WarehouseId == 1 && x.PlmProductId == 778
                && x.StockStatus == StockStatuses.Return);
            ret.Quantity.Should().Be(1m);
            ret.AverageCost.Should().Be(12.5m, "退货库存应继承原销售出库成本");
            var msg = await db.OutboxMessages.SingleAsync(x => x.Path == "/api/webhook/wms-return-cogs"
                && x.PayloadJson.Contains(rma.RmaNo));
            msg.Status.Should().Be("delivered");
            using var payload = JsonDocument.Parse(msg.PayloadJson);
            payload.RootElement.GetProperty("amount").GetDecimal().Should().Be(12.5m);
        }
    }
}
