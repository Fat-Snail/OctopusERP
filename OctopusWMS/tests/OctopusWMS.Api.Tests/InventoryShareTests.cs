using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-17 多渠道库存共享：WMS 预览口径与推送（未配置 OMS 时 skipped）。</summary>
public class InventoryShareTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public InventoryShareTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<(int Code, JsonElement Data)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"));
    }

    [Fact]
    public async Task Preview_OnlySellableDutyPaid_WithPlmAnchor()
    {
        var (code, data) = await Read(await _client.GetAsync("/api/inventory-share/preview"));
        code.Should().Be(200);
        var rows = data.GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(x => x.GetProperty("stockType").GetString() == "duty_paid"
            && x.GetProperty("plmProductId").GetInt64() > 0
            && x.GetProperty("sellableQty").GetInt32() >= 0);
    }

    [Fact]
    public async Task Push_WithoutOmsUrl_ReturnsSkipped_AndRows()
    {
        // 测试环境 OmsBaseUrl 为空：推送应跳过不报错，但仍返回预览数据
        var (code, data) = await Read(await _client.PostAsync("/api/inventory-share/push", null));
        code.Should().Be(200);
        data.GetProperty("status").GetString().Should().Be("skipped");
        data.GetProperty("pushed").GetInt32().Should().Be(0);
        data.GetProperty("rows").EnumerateArray().Should().NotBeEmpty();
    }

    [Fact]
    public async Task ComputeHmac_IsDeterministic()
    {
        var a = InventoryPushService.ComputeHmac("{\"x\":1}", "secret");
        var b = InventoryPushService.ComputeHmac("{\"x\":1}", "secret");
        a.Should().Be(b);
        a.Should().StartWith("sha256=");
        InventoryPushService.ComputeHmac("{\"x\":2}", "secret").Should().NotBe(a);
    }

    [Fact]
    public async Task InTransit_IsCountedSeparately_NotAsSellable()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var svc = scope.ServiceProvider.GetRequiredService<InventoryPushService>();
        var before = await svc.BuildRowsAsync();
        var target = before.First();
        var wh = db.Warehouses.First(x => x.WarehouseCode == target.WarehouseCode);

        // 构造一条在途调拨落到该仓，验证在途进入 InTransitQty 而不进入 SellableQty
        db.Transfers.Add(new WmsTransfer
        {
            TransferCode = $"TR-SHARE-{Guid.NewGuid():N}", FromWarehouseId = wh.WarehouseId,
            ToWarehouseId = wh.WarehouseId, PlmProductId = target.PlmProductId,
            ProductName = target.ProductName, Quantity = 17, StockType = "duty_paid",
            Status = "in_transit", CreatedBy = 1, CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var after = await svc.BuildRowsAsync();
        var row = after.First(x => x.WarehouseCode == target.WarehouseCode && x.PlmProductId == target.PlmProductId);
        row.InTransitQty.Should().Be(target.InTransitQty + 17);
        row.SellableQty.Should().Be(target.SellableQty, "在途不得计入可售");
    }
}
