using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// FIX-06：ASN 收货过账前校验关联头程单的清关状态。
/// 仅有关联清关单的头程货受门禁约束；无清关关联的 ASN 照常收货。
/// 每个测试方法独立 factory（独立内存库），避免状态耦合。
/// </summary>
public class AsnClearanceGateTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;

    public AsnClearanceGateTests()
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

    /// <summary>准备一个处于 receiving 的 ASN，关联头程单，并按需挂一张指定状态的清关单。</summary>
    private (long AsnId, long ItemId, long WarehouseId, string ProductName, long ClearanceId)
        Prepare(string productName, string? clearanceStatus, string asnStockType = "duty_paid")
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var wh = db.Warehouses.First(x => x.WarehouseId == 1);

        var shipment = new WmsHeadwayShipment
        {
            ShipmentNo = $"HW-GATE-{Guid.NewGuid():N}"[..20], TransportMode = "sea",
            OriginWarehouseId = 2, DestinationWarehouseId = wh.WarehouseId,
            Status = "customs", CreatedAt = DateTime.UtcNow,
            Items = new List<WmsHeadwayItem>(),
        };
        db.HeadwayShipments.Add(shipment);
        db.SaveChanges();

        var asn = new WmsAsn
        {
            AsnNo = $"ASN-GATE-{Guid.NewGuid():N}"[..20], HeadwayShipmentId = shipment.ShipmentId,
            WarehouseId = wh.WarehouseId, StockType = asnStockType,
            ExpectedArrivalAt = DateTime.UtcNow, Status = "receiving", CreatedAt = DateTime.UtcNow,
            Items = new List<WmsAsnItem>
            {
                new() { PlmProductId = 1, ProductName = productName, ExpectedQty = 10, ReceivedQty = 0 },
            },
        };
        db.Asns.Add(asn);
        db.SaveChanges();

        long clearanceId = 0;
        if (clearanceStatus is not null)
        {
            var clearance = new WmsCustomsClearance
            {
                ClearanceNo = $"CLR-GATE-{Guid.NewGuid():N}"[..20].ToUpper(),
                HeadwayShipmentId = shipment.ShipmentId, DestinationCountry = "DE",
                CustomsRegime = "9610", Status = clearanceStatus,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            };
            db.Clearances.Add(clearance);
            db.SaveChanges();
            clearanceId = clearance.ClearanceId;
        }
        return (asn.AsnId, asn.Items.Single().ItemId, wh.WarehouseId, productName, clearanceId);
    }

    private async Task<(int Code, string Msg)> Receive(long asnId, long itemId, decimal qty = 10m)
    {
        var (code, _, msg) = await Read(await _client.PutAsJsonAsync($"/api/asn/{asnId}/receive",
            new { lines = new[] { new { itemId, receivedQty = qty, damageQty = 0m } } }));
        return (code, msg);
    }

    private decimal InventoryQty(long warehouseId, string productName)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        return db.Inventories.Where(x => x.WarehouseId == warehouseId && x.ProductName == productName)
            .Sum(x => x.Quantity);
    }

    [Theory]
    [InlineData("detained", "扣关")]
    [InlineData("inspection", "查验")]
    [InlineData("declared", "申报")]
    [InlineData("returned", "退运")]
    [InlineData("destroyed", "销毁")]
    public async Task NonReleasedClearance_BlocksPosting(string status, string msgPart)
    {
        var name = $"GATE-{status}-{Guid.NewGuid():N}"[..24];
        var (asnId, itemId, whId, productName, clearanceId) = Prepare(name, status);

        var (code, msg) = await Receive(asnId, itemId);

        code.Should().Be(400);
        msg.Should().Contain(msgPart);
        InventoryQty(whId, productName).Should().Be(0m, "清关未放行的货不得过账入库");
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            db.Asns.Find(asnId)!.Status.Should().Be("receiving", "被拒后 ASN 仍停留在收货中，未过账");
        }
    }

    [Fact]
    public async Task ReleasedClearance_AllowsPosting()
    {
        var name = $"GATE-OK-{Guid.NewGuid():N}"[..24];
        var (asnId, itemId, whId, productName, _) = Prepare(name, "released");

        var (code, msg) = await Receive(asnId, itemId);

        code.Should().Be(200, msg);
        InventoryQty(whId, productName).Should().Be(10m, "清关放行后正常过账");
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            db.Asns.Find(asnId)!.Status.Should().Be("completed");
        }
    }

    [Fact]
    public async Task NoClearanceReference_AllowsPosting()
    {
        // 无清关单关联的 ASN（保税入区/国内调拨/普通采购）不受门禁影响
        var name = $"GATE-NOCLR-{Guid.NewGuid():N}"[..24];
        var (asnId, itemId, whId, productName, clearanceId) = Prepare(name, null);
        clearanceId.Should().Be(0);

        var (code, msg) = await Receive(asnId, itemId);
        code.Should().Be(200, msg);
        InventoryQty(whId, productName).Should().Be(10m);
    }

    [Fact]
    public async Task DetainedClearance_NoHeadwayAsn_AllowsPosting()
    {
        // ASN 未关联头程单时，即使系统里存在 detained 清关单也不应误伤
        var name = $"GATE-NOHW-{Guid.NewGuid():N}"[..24];
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var wh = db.Warehouses.First(x => x.WarehouseId == 1);
            var asn = new WmsAsn
            {
                AsnNo = $"ASN-NOHW-{Guid.NewGuid():N}"[..20], HeadwayShipmentId = null,
                WarehouseId = wh.WarehouseId, StockType = "duty_paid",
                ExpectedArrivalAt = DateTime.UtcNow, Status = "receiving", CreatedAt = DateTime.UtcNow,
                Items = new List<WmsAsnItem>
                {
                    new() { PlmProductId = 1, ProductName = name, ExpectedQty = 5 },
                },
            };
            db.Asns.Add(asn);
            db.SaveChanges();
            var itemId = asn.Items.Single().ItemId;
            var asnId = asn.AsnId;

            var (code, msg) = await Receive(asnId, itemId, 5m);
            code.Should().Be(200, msg);
        }
        InventoryQty(1, name).Should().Be(5m);
    }

    [Fact]
    public async Task DetainedClearance_BlocksDiffConfirmPosting()
    {
        // 差异确认路径同样受门禁约束：短装登记挂起后，扣关状态下确认差异不得过账
        var name = $"GATE-DIFF-{Guid.NewGuid():N}"[..24];
        var (asnId, itemId, whId, productName, clearanceId) = Prepare(name, "detained");

        var (recvCode, _) = await Receive(asnId, itemId, 8m); // 短装 2 件 → 生成差异，挂起
        recvCode.Should().Be(200, "登记实收与生成差异不受门禁拦截");
        InventoryQty(whId, productName).Should().Be(0m, "有差异时本就挂起不过账");

        long diffId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            diffId = db.ReceivingDiffs.First(x => x.AsnId == asnId).DiffId;
        }
        var (code, _, msg) = await Read(await _client.PutAsJsonAsync($"/api/asn/diffs/{diffId}/confirm",
            new { approved = true }));
        code.Should().Be(400);
        msg.Should().Contain("扣关");
        InventoryQty(whId, productName).Should().Be(0m, "扣关货不得借差异确认入库");

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            db.ReceivingDiffs.Find(diffId)!.Status.Should().Be("pending",
                "门禁前置：被拒后差异单仍挂起，清关放行后可重试，不得永久卡死");
        }

        // 清关放行后重试同一差异确认，应成功过账 8 件（接受实收）
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            db.Clearances.Find(clearanceId)!.Status = "released";
            db.SaveChanges();
        }
        var (retryCode, _, retryMsg) = await Read(await _client.PutAsJsonAsync($"/api/asn/diffs/{diffId}/confirm",
            new { approved = true }));
        retryCode.Should().Be(200, retryMsg);
        InventoryQty(whId, productName).Should().Be(8m, "放行后重试差异确认应正常过账");
    }
}
