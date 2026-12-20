using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// 相反方向：OMS 订单在 WMS 发货后必须回写 OMS。验收真实路由、载荷和等待结果，
/// 而不是只测试 OMS 接收端本身。
/// </summary>
public class OmsShipCallbackTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string WmsSecret = "wms-shared-secret-dev";

    private static string Sign(string body)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(WmsSecret));
        return "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    }

    private static async Task<HttpResponseMessage> PostSigned(HttpClient client, string path, object payload)
    {
        var body = JsonSerializer.Serialize(payload);
        using var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("X-Wms-Signature", Sign(body));
        return await client.SendAsync(req);
    }

    [Fact]
    public async Task Ship_OmsLinkedOutbound_AwaitsAndSendsShippedCallback()
    {
        var omsOrderId = Random.Shared.NextInt64(7_000_000, 7_999_999);
        var captured = new CapturingHandler();
        using var baseFactory = new WmsTestFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Webhooks:OmsBaseUrl"] = "http://oms.test",
                    ["Webhooks:OmsSecret"] = "oms-webhook-secret-dev",
                }));
            builder.ConfigureServices(services =>
                services.AddSingleton<IHttpClientFactory>(new CapturingHttpClientFactory(captured)));
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var create = await PostSigned(client, "/api/webhook/oms-create-outbound", new
        {
            omsOrderId,
            orderNo = $"OMS-SHIP-{omsOrderId}",
            warehouseCode = "WH-001",
            recipient = "回写验收买家",
            shipAddress = "深圳市测试路 2 号",
            createdBy = 3L,
            items = new[]
            {
                new { plmProductId = 1L, productName = "iPhone 15 Pro", spec = "256GB", quantity = 1m },
            },
        });
        var createDoc = await create.Content.ReadFromJsonAsync<JsonDocument>(Json);
        createDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var outboundId = createDoc.RootElement.GetProperty("data").GetProperty("outboundId").GetInt64();

        var ship = await client.PutAsync($"/api/outbound/{outboundId}/ship", null);
        var shipDoc = await ship.Content.ReadFromJsonAsync<JsonDocument>(Json);
        shipDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);

        captured.Requests.Should().ContainSingle(x =>
            x.Path == "/api/webhook/wms/shipped" && x.Method == "POST");
        var callback = captured.Requests.Single(x => x.Path == "/api/webhook/wms/shipped");
        using var body = JsonDocument.Parse(callback.Body);
        body.RootElement.GetProperty("omsOrderId").GetInt64().Should().Be(omsOrderId);
        body.RootElement.GetProperty("wmsOutboundOrderId").GetInt64().Should().Be(outboundId);
        callback.Signature.Should().StartWith("sha256=");

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.OutboundOrders.Single(x => x.OutboundId == outboundId).Status.Should().Be("shipped");
    }

    [Fact]
    public async Task FailedOmsCallback_RemainsInOutbox_AndCanBeRetried()
    {
        var omsOrderId = Random.Shared.NextInt64(7_000_000, 7_999_999);
        var captured = new CapturingHandler { Fail = true };
        using var baseFactory = new WmsTestFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Webhooks:OmsBaseUrl"] = "http://oms.test",
                    ["Webhooks:OmsSecret"] = "oms-webhook-secret-dev",
                }));
            builder.ConfigureServices(services =>
                services.AddSingleton<IHttpClientFactory>(new CapturingHttpClientFactory(captured)));
        });
        using var client = factory.CreateClient();
        var created = await PostSigned(client, "/api/webhook/oms-create-outbound", new
        {
            omsOrderId, orderNo = $"OMS-OUTBOX-{omsOrderId}", warehouseCode = "WH-001",
            recipient = "发件箱验收", createdBy = 3L,
            items = new[] { new { plmProductId = 1L, productName = "iPhone 15 Pro", spec = "256GB", quantity = 1m } },
        });
        var createdDoc = await created.Content.ReadFromJsonAsync<JsonDocument>(Json);
        var outboundId = createdDoc!.RootElement.GetProperty("data").GetProperty("outboundId").GetInt64();
        var ship = await client.PutAsync($"/api/outbound/{outboundId}/ship", null);
        var shipDoc = await ship.Content.ReadFromJsonAsync<JsonDocument>(Json);
        shipDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, "下游失败不能回滚已发生的实物发货");

        long messageId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var row = db.OutboxMessages.Single(x => x.Path == "/api/webhook/wms/shipped");
            row.Status.Should().Be("pending");
            row.Attempts.Should().Be(1);
            row.LastError.Should().NotBeNullOrWhiteSpace();
            messageId = row.Id;
            row.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }

        captured.Fail = false;
        using (var scope = factory.Services.CreateScope())
        {
            var outbox = scope.ServiceProvider.GetRequiredService<WmsOutboxService>();
            (await outbox.DispatchDueAsync()).Should().Be(1);
        }
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var row = db.OutboxMessages.Single(x => x.Id == messageId);
            row.Status.Should().Be("delivered");
            row.Attempts.Should().Be(2);
            row.DeliveredAt.Should().NotBeNull();
        }
        captured.Requests.Count(x => x.Path == "/api/webhook/wms/shipped").Should().Be(2);
    }

    private sealed record CapturedRequest(string Path, string Method, string Body, string? Signature);

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = new();
        public bool Fail { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new CapturedRequest(
                request.RequestUri?.AbsolutePath ?? "",
                request.Method.Method,
                body,
                request.Headers.TryGetValues("X-Oms-Signature", out var values) ? values.FirstOrDefault() : null));
            if (Fail)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"code":200,"msg":"ok","data":{}}""", Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class CapturingHttpClientFactory(CapturingHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
