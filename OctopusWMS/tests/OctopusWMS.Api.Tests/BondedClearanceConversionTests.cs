using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// FIX-05：清关放行时保税库存转完税库存（bonded → duty_paid）。
/// 每个测试方法使用独立 factory（独立内存库），避免库存转换污染其它用例。
/// </summary>
public class BondedClearanceConversionTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;

    public BondedClearanceConversionTests()
    {
        _factory = new WmsTestFactory();
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private static async Task<(int Code, JsonElement Data, string Msg)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"),
            doc.RootElement.GetProperty("msg").GetString() ?? "");
    }

    private (long HeadwayId, long WarehouseId, long DressId) GetHeadwayContext()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var headway = db.HeadwayShipments.First(x => x.ShipmentNo == "HW-DEMO-0003");
        return (headway.ShipmentId, headway.DestinationWarehouseId, DemoPlmCatalog.Dress.ProductId);
    }

    private async Task<(long Id, string No)> CreateHeadwayClearance(long headwayId)
    {
        var (_, data, _) = await Read(await _client.PostAsJsonAsync("/api/customs-clearance", new
        {
            headwayShipmentId = (long?)headwayId, destinationCountry = "CN", customsRegime = "1210"
        }));
        return (data.GetProperty("clearanceId").GetInt64(), data.GetProperty("clearanceNo").GetString()!);
    }

    private async Task Transition(long id, string status)
    {
        var (code, _, msg) = await Read(await _client.PutAsJsonAsync($"/api/customs-clearance/{id}/status",
            new { status, note = "测试流转" }));
        code.Should().Be(200, msg);
    }

    [Fact]
    public async Task Released_ConvertsBondedToDutyPaid_WithLedger()
    {
        var (headwayId, warehouseId, dressId) = GetHeadwayContext();
        var (id, clearanceNo) = await CreateHeadwayClearance(headwayId);

        await Transition(id, "released");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var bonded = db.Inventories.First(x => x.WarehouseId == warehouseId
            && x.PlmProductId == dressId && x.StockStatus == "available" && x.CustomsStatus == "bonded");
        var dutyPaid = db.Inventories.FirstOrDefault(x => x.WarehouseId == warehouseId
            && x.PlmProductId == dressId && x.StockStatus == "available" && x.CustomsStatus == "duty_paid");

        bonded.Quantity.Should().Be(50m, "头程 150 件从保税库存 200 中转出");
        dutyPaid.Should().NotBeNull();
        dutyPaid!.Quantity.Should().Be(150m, "同量转入完税库存");

        var ledgers = db.BondedLedgers.Where(x => x.RefType == "CLEARANCE" && x.RefNo == clearanceNo).ToList();
        ledgers.Should().HaveCount(2, "保税出账与完税入账各留一笔流水");
        ledgers.Single(x => x.StockStatus == "available" && x.CustomsStatus == "bonded").Quantity.Should().Be(-150m);
        ledgers.Single(x => x.StockStatus == "available" && x.CustomsStatus == "duty_paid").Quantity.Should().Be(150m);
    }

    [Fact]
    public async Task InspectionStatus_DoesNotConvert()
    {
        var (headwayId, warehouseId, dressId) = GetHeadwayContext();
        var (id, clearanceNo) = await CreateHeadwayClearance(headwayId);

        await Transition(id, "inspection");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var bonded = db.Inventories.First(x => x.WarehouseId == warehouseId
            && x.PlmProductId == dressId && x.StockStatus == "available" && x.CustomsStatus == "bonded");
        bonded.Quantity.Should().Be(200m, "未放行的状态不得转换库存");
        db.BondedLedgers.Any(x => x.RefType == "CLEARANCE" && x.RefNo == clearanceNo).Should().BeFalse();
    }

    [Fact]
    public async Task DetainedThenReleased_AlsoConverts()
    {
        // 扣关异常处理后放行（detained → released）同样应触发转换
        var (headwayId, warehouseId, dressId) = GetHeadwayContext();
        var (id, clearanceNo) = await CreateHeadwayClearance(headwayId);
        await Transition(id, "detained");

        await Transition(id, "released");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var dutyPaid = db.Inventories.FirstOrDefault(x => x.WarehouseId == warehouseId
            && x.PlmProductId == dressId && x.StockStatus == "available" && x.CustomsStatus == "duty_paid");
        dutyPaid.Should().NotBeNull();
        dutyPaid!.Quantity.Should().Be(150m);
        db.BondedLedgers.Count(x => x.RefType == "CLEARANCE" && x.RefNo == clearanceNo).Should().Be(2);
    }

    [Fact]
    public async Task ReleasedTwice_IsRejected_NoDoubleConversion()
    {
        var (headwayId, warehouseId, dressId) = GetHeadwayContext();
        var (id, _) = await CreateHeadwayClearance(headwayId);
        await Transition(id, "released");

        var (code, _, msg) = await Read(await _client.PutAsJsonAsync($"/api/customs-clearance/{id}/status",
            new { status = "released", note = "重复放行" }));
        code.Should().Be(400);
        msg.Should().Contain("非法");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var dutyPaid = db.Inventories.FirstOrDefault(x => x.WarehouseId == warehouseId
            && x.PlmProductId == dressId && x.StockStatus == "available" && x.CustomsStatus == "duty_paid");
        dutyPaid!.Quantity.Should().Be(150m, "重复放行被拒，不得二次转换");
    }

    [Fact]
    public async Task ClearanceWithoutHeadway_DoesNotConvert()
    {
        // 关联出库单的清关单（出口方向）不涉及保税进口转完税
        var (_, data, _) = await Read(await _client.PostAsJsonAsync("/api/customs-clearance", new
        {
            outboundId = (long?)1, destinationCountry = "DE", customsRegime = "9610"
        }));
        var id = data.GetProperty("clearanceId").GetInt64();
        var no = data.GetProperty("clearanceNo").GetString()!;

        await Transition(id, "released");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.BondedLedgers.Any(x => x.RefType == "CLEARANCE" && x.RefNo == no).Should().BeFalse();
    }

    [Fact]
    public async Task DutyPaidOutbound_CanConsumeConvertedStock()
    {
        var (headwayId, warehouseId, dressId) = GetHeadwayContext();
        var (id, _) = await CreateHeadwayClearance(headwayId);
        await Transition(id, "released");

        // 建完税出库单（国内单，无目的国，绕开申报/禁限运校验），消耗转换后的库存
        long outboundId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var order = new WmsOutboundOrder
            {
                OutboundType = "sales", WarehouseId = warehouseId, StockType = "duty_paid",
                Status = "pending", Recipient = "买家", CreatedBy = 1, CreatedAt = DateTime.UtcNow,
                Items = new List<WmsOutboundItem>
                {
                    new() { PlmProductId = dressId, ProductName = DemoPlmCatalog.Dress.ProductName, RequestedQty = 10 }
                },
            };
            db.OutboundOrders.Add(order);
            db.SaveChanges();
            outboundId = order.OutboundId;
        }

        var (shipCode, _, shipMsg) = await Read(await _client.PutAsync($"/api/outbound/{outboundId}/ship", null));
        shipCode.Should().Be(200, shipMsg);

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var dutyPaid = verifyDb.Inventories.First(x => x.WarehouseId == warehouseId
            && x.PlmProductId == dressId && x.StockStatus == "available" && x.CustomsStatus == "duty_paid");
        dutyPaid.Quantity.Should().Be(140m, "转换后的完税库存 150 应可被出库单扣减 10");
    }
}
