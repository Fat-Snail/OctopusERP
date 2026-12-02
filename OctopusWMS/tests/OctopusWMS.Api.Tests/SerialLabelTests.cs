using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-12 序列号唯一、贴标/换标作业 FEFO 与状态流转。</summary>
public class SerialLabelTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public SerialLabelTests(WmsTestFactory factory)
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

    private long WarehouseId()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        return db.Warehouses.First(x => x.WarehouseCode == "WH-CN-NINGBO").WarehouseId;
    }

    private long CreateSerial(string serialNo, string productCode, DateTime expiry)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var item = new WmsSerialNumber
        {
            SerialNo = serialNo, PlmProductId = 999001, ProductName = "CB12 测试商品", ProductCode = productCode,
            WarehouseId = WarehouseId(),
            StockType = "bonded", ExpiryDate = expiry, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.SerialNumbers.Add(item);
        db.SaveChanges();
        return item.SerialId;
    }

    [Fact]
    public async Task Seed_HasSerialsAndOrder()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.SerialNumbers.Any(x => x.SerialNo == "SN-DEMO-0001").Should().BeTrue();
        db.LabelingOrders.Any(x => x.LabelOrderNo == "LB-DEMO-0001").Should().BeTrue();
    }

    [Fact]
    public async Task Register_DuplicateSerial_IsRejected()
    {
        var no = $"SN-CB12-{Guid.NewGuid():N}";
        var payload = new { serialNo = no, plmProductId = 999001L, productName = "CB12", productCode = "CB12-DUP", warehouseId = WarehouseId() };
        (await Read(await _client.PostAsJsonAsync("/api/serials", payload))).Code.Should().Be(200);
        var (code, _, msg) = await Read(await _client.PostAsJsonAsync("/api/serials", payload));
        code.Should().Be(400);
        msg.Should().Contain("已存在");
    }

    [Fact]
    public async Task ExecuteLabelOrder_UsesFefo_AndUpdatesFnsku()
    {
        var code = $"CB12-FEFO-{Guid.NewGuid():N}";
        CreateSerial($"SN-{Guid.NewGuid():N}", code, DateTime.UtcNow.AddMonths(9));
        var soon = CreateSerial($"SN-{Guid.NewGuid():N}", code, DateTime.UtcNow.AddDays(10));

        var (createCode, order, _) = await Read(await _client.PostAsJsonAsync("/api/serials/orders",
            new { labelType = "label", warehouseId = WarehouseId(), plmProductId = 999001L, productName = "CB12",
                toFnsku = "X00CB12", quantity = 1 }));
        createCode.Should().Be(200);
        long orderId = order.GetProperty("labelOrderId").GetInt64();

        var (code2, result, _) = await Read(await _client.PostAsJsonAsync($"/api/serials/orders/{orderId}/execute", new { }));
        code2.Should().Be(200);
        result.GetProperty("processed").GetInt32().Should().Be(1);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.SerialNumbers.Find(soon)!.Fnsku.Should().Be("X00CB12");
        db.SerialNumbers.Find(soon)!.Status.Should().Be("labeled");
        db.LabelingOrders.Find(orderId)!.Status.Should().Be("done");
    }

    [Fact]
    public async Task ExecuteLabelOrder_InsufficientSerials_IsRejected()
    {
        var (code, order, _) = await Read(await _client.PostAsJsonAsync("/api/serials/orders",
            new { labelType = "relabel", warehouseId = WarehouseId(), plmProductId = 999002L, productName = "CB12",
                fromFnsku = "OLD", toFnsku = "NEW", quantity = 3 }));
        code.Should().Be(200);
        long orderId = order.GetProperty("labelOrderId").GetInt64();
        var (execCode, _, msg) = await Read(await _client.PostAsJsonAsync($"/api/serials/orders/{orderId}/execute", new { }));
        execCode.Should().Be(400);
        msg.Should().Contain("序列号不足");
    }
}
