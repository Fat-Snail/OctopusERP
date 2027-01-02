using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusOMS.Api.Persistence;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>P3：CRM 报价转订单内部通道鉴权与创建回归。</summary>
public class InternalQuoteOrderTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private readonly OmsTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Secret = "retail-internal-secret-dev";

    public InternalQuoteOrderTests(OmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private static HttpRequestMessage Req(object body, string? secret = Secret)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/internal/quote-order")
        {
            Content = JsonContent.Create(body),
        };
        if (secret != null) req.Headers.Add("X-Internal-Secret", secret);
        return req;
    }

    [Fact]
    public async Task WithoutSecret_IsUnauthorized()
    {
        var resp = await _client.SendAsync(Req(new
        {
            shopId = 1L,
            externalOrderNo = (string?)null,
            customerName = "无权限测试",
            customerPhone = (string?)null,
            shipAddress = (string?)null,
            orderDate = (DateTime?)null,
            createdBy = 1L,
            items = new[] { new { channelSkuCode = "X", productName = "X", spec = (string?)null, quantity = 1m, unitPrice = 1m } },
        }, secret: null));
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WithSecret_CreatesOrderWithLockedPrice()
    {
        var body = new
        {
            shopId = 1L,
            externalOrderNo = $"CRM-QUOTE-TEST-{Guid.NewGuid():N}",
            customerName = "报价转订单测试客户",
            customerPhone = "13800000000",
            shipAddress = "测试地址",
            createdBy = 1L,
            items = new[]
            {
                new { channelSkuCode = "TQ-TEST-001", productName = "测试商品", spec = "标准", quantity = 2m, unitPrice = 88m },
            },
        };
        var resp = await _client.SendAsync(Req(body));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var orderNo = doc.RootElement.GetProperty("data").GetProperty("orderNo").GetString();
        orderNo.Should().NotBeNullOrEmpty();

        // 幂等：同外部单号重复提交返回同一订单
        var again = await _client.SendAsync(Req(body));
        var againDoc = await again.Content.ReadFromJsonAsync<JsonDocument>(Json);
        againDoc!.RootElement.GetProperty("data").GetProperty("orderNo").GetString().Should().Be(orderNo);
    }

    [Fact]
    public async Task MissingShop_IsRejected()
    {
        var resp = await _client.SendAsync(Req(new
        {
            shopId = 0L,
            items = new[] { new { channelSkuCode = "X", productName = "X", spec = "", quantity = 1m, unitPrice = 1m } },
        }));
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
    }

    [Fact]
    public async Task WithPlmProductId_PersistsItemPlmIdAndRegistersSkuMapping()
    {
        // 独立站自 ERP 目录下单：SKU 在 OMS 侧原本没有渠道映射，但下单载荷自带 PLM 商品 ID，
        // 必须直接落到明细并回写 SKU 映射，否则下推 WMS 会因 PlmProductId=0 被拒。
        var sku = $"DTC-TEST-SKU-{Guid.NewGuid():N}"[..24];
        var externalNo = $"DTC-TEST-{Guid.NewGuid():N}";
        var body = new
        {
            shopId = 1L,
            externalOrderNo = externalNo,
            customerName = "独立站客户",
            shipAddress = "测试地址",
            createdBy = 1L,
            items = new[]
            {
                new { channelSkuCode = sku, productName = "带PLM映射的商品", spec = "标准", quantity = 1m, unitPrice = 99m, plmProductId = 20016L },
            },
        };
        var resp = await _client.SendAsync(Req(body));
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var orderId = doc.RootElement.GetProperty("data").GetProperty("orderId").GetInt64();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var order = await db.Orders.Include(o => o.Items).FirstAsync(o => o.OrderId == orderId);
        order.Items.Should().ContainSingle(i => i.ChannelSkuCode == sku && i.PlmProductId == 20016);
        db.SkuMappings.Any(m => m.ChannelSkuCode == sku && m.PlmProductId == 20016).Should().BeTrue();
    }
}
