using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using OctopusCommon.Security;
using OctopusWMS.Api.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 内部库存接口（供零售商城）：按 PlmProductId 查库存行 + 增量冻结。
/// 鉴权：X-Internal-Secret（Test 环境回退 DevelopmentDefault）。
/// </summary>
public class InventoryInternalTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private const string Secret = InternalApiSecret.DevelopmentDefault;

    public InventoryInternalTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private long SeedInventory(long plmProductId, decimal qty)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var inv = new WmsInventory
        {
            WarehouseId = 1,
            PlmProductId = plmProductId,
            ProductName = "内部接口测试品",
            ProductCode = $"SKU-INT-{plmProductId}",
            Unit = "件",
            StockType = "duty_paid",
            Quantity = qty,
            LockedQuantity = 0,
            UpdatedAt = DateTime.UtcNow,
        };
        db.Inventories.Add(inv);
        db.SaveChanges();
        return inv.InventoryId;
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string url, object? body = null, string? secret = Secret)
    {
        var req = new HttpRequestMessage(method, url);
        if (secret != null) req.Headers.Add("X-Internal-Secret", secret);
        if (body != null) req.Content = JsonContent.Create(body);
        return await _client.SendAsync(req);
    }

    [Fact]
    public async Task ByProduct_WithoutSecret_Returns401()
    {
        var pid = 9101L;
        SeedInventory(pid, 10);
        var resp = await Send(HttpMethod.Get, $"/api/inventory/internal/by-product/{pid}", secret: null);
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ByProduct_WithSecret_ReturnsRows()
    {
        var pid = 9102L;
        var invId = SeedInventory(pid, 10);
        var resp = await Send(HttpMethod.Get, $"/api/inventory/internal/by-product/{pid}");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("code").GetInt32().Should().Be(200);
        var rows = body.GetProperty("data").EnumerateArray().ToList();
        rows.Should().ContainSingle();
        rows[0].GetProperty("inventoryId").GetInt64().Should().Be(invId);
        rows[0].GetProperty("availableQuantity").GetDecimal().Should().Be(10);
    }

    [Fact]
    public async Task FreezeDelta_AddsAndReleases_OnLockedQuantity()
    {
        var pid = 9103L;
        var invId = SeedInventory(pid, 100);

        var add = await Send(HttpMethod.Post, $"/api/inventory/internal/{invId}/freeze-delta", new { delta = 5m });
        (await add.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("lockedQuantity").GetDecimal().Should().Be(5);

        var release = await Send(HttpMethod.Post, $"/api/inventory/internal/{invId}/freeze-delta", new { delta = -5m });
        (await release.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("lockedQuantity").GetDecimal().Should().Be(0);
    }

    [Fact]
    public async Task FreezeDelta_OverLimit_Returns400()
    {
        var pid = 9104L;
        var invId = SeedInventory(pid, 10);
        var resp = await Send(HttpMethod.Post, $"/api/inventory/internal/{invId}/freeze-delta", new { delta = 11m });
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("code").GetInt32().Should().Be(400);
    }
}