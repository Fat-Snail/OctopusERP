using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusOMS.Api.Channels;
using OctopusOMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>
/// CB-18 跨境平台订单接入：
/// 4 个仿真渠道诊断 → 拉单带目的国/币种/平台订单号 → 未映射 SKU 落异常单 → SKU 映射解析。
/// </summary>
public class CrossBorderOrderTests : IClassFixture<OmsTestFactory>
{
    private readonly OmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CrossBorderOrderTests(OmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private long ShopId(string shopCode)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        return db.Shops.First(x => x.ShopCode == shopCode).ShopId;
    }

    private void ClearOrders(long shopId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        db.Orders.RemoveRange(db.Orders.Where(o => o.ShopId == shopId));
        db.SaveChanges();
    }

    [Fact]
    public async Task Diagnostics_RecognizeFourCrossBorderChannelsAsSimulated()
    {
        var resp = await _client.GetAsync("/api/channel-sync/adapters");
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        var adapters = doc.RootElement.GetProperty("data").EnumerateArray().ToList();

        foreach (var code in new[] { "AMAZON", "SHOPIFY", "TIKTOK", "TEMU" })
        {
            adapters.Should().Contain(a =>
                a.GetProperty("channelCode").GetString() == code &&
                a.GetProperty("mode").GetString() == "simulated");
        }
    }

    [Theory]
    [InlineData("AMZ-US", "AMAZON", "US", "USD")]
    [InlineData("SHP-EU", "SHOPIFY", "DE", "EUR")]
    [InlineData("TT-US", "TIKTOK", "US", "USD")]
    [InlineData("TEMU-EU", "TEMU", "DE", "EUR")]
    public async Task Sync_CrossBorderOrders_CarryCountryCurrencyAndPlatformOrderNo(
        string shopCode, string channelCode, string country, string currency)
    {
        var shopId = ShopId(shopCode);
        ClearOrders(shopId);

        var resp = await _client.PostAsync($"/api/channel-sync/sync/{shopId}", null);
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("channelCode").GetString().Should().Be(channelCode);
        data.GetProperty("created").GetInt32().Should().Be(3);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var orders = await db.Orders.Include(o => o.Items).Where(o => o.ShopId == shopId).ToListAsync();
        orders.Should().HaveCount(3);

        var normal = orders.Single(o => o.ExternalOrderNo == $"{channelCode}-CB-0001");
        normal.DestinationCountry.Should().Be(country);
        normal.Currency.Should().Be(currency);
        normal.CurrencyCode.Should().Be(currency);
        normal.PlatformOrderNo.Should().Be(normal.ExternalOrderNo);
        normal.Status.Should().Be("paid");
        normal.Items.Single().PlmProductId.Should().Be(4, "已映射 SKU 应解析到 PLM 商品 4");

        var exception = orders.Single(o => o.ExternalOrderNo == $"{channelCode}-CB-0002");
        exception.Status.Should().Be("exception");
        exception.Remark.Should().Contain($"{channelCode}-SKU-UNMAPPED");
    }

    [Fact]
    public void CrossBorderAdapters_ResolveToConcreteTypes()
    {
        using var scope = _factory.Services.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<ChannelAdapterFactory>();
        factory.GetAdapter("AMAZON").Should().BeOfType<AmazonChannelAdapter>();
        factory.GetAdapter("SHOPIFY").Should().BeOfType<ShopifyChannelAdapter>();
        factory.GetAdapter("TIKTOK").Should().BeOfType<TikTokChannelAdapter>();
        factory.GetAdapter("TEMU").Should().BeOfType<TemuChannelAdapter>();
    }
}
