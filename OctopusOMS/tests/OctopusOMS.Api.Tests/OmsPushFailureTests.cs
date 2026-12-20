using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

/// <summary>WMS 未成功创单时，OMS 不能把订单推进到 processing，否则重试会被永久挡住。</summary>
public class OmsPushFailureTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task PushWms_WhenWmsUnavailable_KeepsOrderPaidAndRetryable()
    {
        using var baseFactory = new OmsTestFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Webhooks:WmsBaseUrl"] = "http://wms.fail" })));
        using var client = factory.CreateClient();

        var create = await client.PostAsJsonAsync("/api/order", new
        {
            shopId = 1L,
            externalOrderNo = $"PUSH-FAIL-{Guid.NewGuid():N}",
            customerName = "下推失败验收",
            items = new[]
            {
                new { channelSkuCode = "TB-IPH15PRO-256", productName = "iPhone", spec = "256GB", quantity = 1m, unitPrice = 100m },
            },
        });
        var created = await create.Content.ReadFromJsonAsync<JsonDocument>(Json);
        var orderId = created!.RootElement.GetProperty("data").GetProperty("orderId").GetInt64();
        await client.PutAsJsonAsync($"/api/order/{orderId}/pay", new { amount = 100m });

        var push = await client.PutAsync($"/api/order/{orderId}/push-wms", null);
        var pushed = await push.Content.ReadFromJsonAsync<JsonDocument>(Json);
        pushed!.RootElement.GetProperty("code").GetInt32().Should().Be(400);

        var order = await client.GetFromJsonAsync<JsonDocument>($"/api/order/{orderId}");
        var data = order!.RootElement.GetProperty("data");
        data.GetProperty("status").GetString().Should().Be("paid");
        data.GetProperty("wmsOutboundOrderId").ValueKind.Should().Be(JsonValueKind.Null);
    }
}
