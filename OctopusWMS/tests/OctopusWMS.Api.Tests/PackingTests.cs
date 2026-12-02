using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-08 装箱单与提单：逐箱 SKU、按箱收货回写 ASN、提单唯一性。</summary>
public class PackingTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public PackingTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static async Task<(int Code, JsonElement Data, string Msg)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"),
            doc.RootElement.GetProperty("msg").GetString() ?? "");
    }

    private (long AsnId, long PackingListId) CreateFixtures()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var code = $"CB08-{Guid.NewGuid():N}";
        var asn = new WmsAsn
        {
            AsnNo = $"ASN-CB08-{Guid.NewGuid():N}", WarehouseId = db.Warehouses.First(x => x.WarehouseCode == "WH-CN-NINGBO").WarehouseId,
            StockType = "bonded", ExpectedArrivalAt = DateTime.UtcNow.AddDays(2), Status = "scheduled",
            CreatedAt = DateTime.UtcNow,
            Items = new List<WmsAsnItem>
            {
                new() { PlmProductId = DemoPlmCatalog.Dress.ProductId, ProductName = DemoPlmCatalog.Dress.ProductName,
                    ProductCode = code, ExpectedQty = 100 },
            },
        };
        db.Asns.Add(asn);
        db.SaveChanges();
        var list = new WmsPackingList
        {
            PackingListNo = $"PL-CB08-{Guid.NewGuid():N}", WarehouseId = asn.WarehouseId,
            CreatedAt = DateTime.UtcNow, PackageCount = 1,
            Items = new List<WmsPackingItem>
            {
                new() { BoxNo = "BOX-CB08-01", PlmProductId = DemoPlmCatalog.Dress.ProductId,
                    ProductName = DemoPlmCatalog.Dress.ProductName, ProductCode = code,
                    Quantity = 40, GrossWeight = 20m, NetWeight = 19m },
            },
        };
        db.PackingLists.Add(list);
        db.SaveChanges();
        return (asn.AsnId, list.PackingListId);
    }

    [Fact]
    public async Task Seed_HasPackingAndBills()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.PackingLists.Any(x => x.PackingListNo == "PL-DEMO-0001").Should().BeTrue();
        db.BillOfLadings.Any(x => x.BlNo == "MBL-DEMO-0001").Should().BeTrue();
    }

    [Fact]
    public async Task ReceiveBox_AccumulatesAsnReceivedQty()
    {
        var (asnId, packingId) = CreateFixtures();
        var (code, data, _) = await Read(await _client.PostAsJsonAsync($"/api/packing/lists/{packingId}/receive-box",
            new { asnId, boxNo = "BOX-CB08-01" }));
        code.Should().Be(200);
        data.GetProperty("lines")[0].GetProperty("receivedQty").GetDecimal().Should().Be(40m);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.AsnItems.First(x => x.AsnId == asnId).ReceivedQty.Should().Be(40m);
    }

    [Fact]
    public async Task ReceiveBox_UnknownBox_IsRejected()
    {
        var (asnId, packingId) = CreateFixtures();
        var (code, _, msg) = await Read(await _client.PostAsJsonAsync($"/api/packing/lists/{packingId}/receive-box",
            new { asnId, boxNo = "BOX-NOT-EXIST" }));
        code.Should().Be(400);
        msg.Should().Contain("不在装箱单");
    }

    [Fact]
    public async Task CreateBill_RejectsDuplicateNo()
    {
        var no = $"AWB-CB08-{Guid.NewGuid():N}";
        var payload = new { blNo = no, blType = "AWB", carrier = "SIM-AIR", issueAt = DateTime.UtcNow };
        (await Read(await _client.PostAsJsonAsync("/api/packing/bills", payload))).Code.Should().Be(200);
        var (code, _, msg) = await Read(await _client.PostAsJsonAsync("/api/packing/bills", payload));
        code.Should().Be(400);
        msg.Should().Contain("已存在");
    }
}
