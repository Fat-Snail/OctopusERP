extern alias WmsApi;

using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WmsApi::OctopusWMS.Api.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using WmsProgram = WmsApi::Program;

namespace OctopusOMS.Api.Tests;

/// <summary>
/// 真正跨两个 API 的端到端测试：OMS 与 WMS 是两份独立 Program、两个独立内存库，
/// 下推和回写都经 HTTP 管道与 HMAC 签名，不使用接收端直调或响应桩。
/// </summary>
public class RealOmsWmsFlowTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task PaidOrder_PushWms_Ship_Callback_TurnsOrderShipped()
    {
        var router = new CrossServiceRouter();
        using var omsBase = new OmsTestFactory();
        using var omsFactory = omsBase.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Webhooks:WmsBaseUrl"] = "http://wms.test",
                    ["Webhooks:WmsSecret"] = "wms-shared-secret-dev",
                    ["WmsSync:SharedSecret"] = "oms-webhook-secret-dev",
                }));
            builder.ConfigureServices(services => services.AddSingleton<IHttpClientFactory>(router));
        });
        using var wmsFactory = new WmsFlowFactory(router);
        using var omsClient = omsFactory.CreateClient();
        using var wmsClient = wmsFactory.CreateClient();
        router.Oms = omsClient;
        router.Wms = wmsClient;

        // 1. OMS 创建并支付订单（正常 HTTP API + 测试认证）。
        var create = await omsClient.PostAsJsonAsync("/api/order", new
        {
            shopId = 1L,
            externalOrderNo = $"REAL-E2E-{Guid.NewGuid():N}",
            customerName = "真实跨服务买家",
            items = new[]
            {
                new { channelSkuCode = "TB-IPH15PRO-256", productName = "iPhone 15 Pro", spec = "256GB", quantity = 1m, unitPrice = 100m },
            },
        });
        var createDoc = await create.Content.ReadFromJsonAsync<JsonDocument>(Json);
        createDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var orderId = createDoc.RootElement.GetProperty("data").GetProperty("orderId").GetInt64();
        (await omsClient.PutAsJsonAsync($"/api/order/{orderId}/pay", new { amount = 100m }))
            .IsSuccessStatusCode.Should().BeTrue();

        // 2. 下推 WMS：路由到真实 WMS Program，由它创建待出库单。
        var push = await omsClient.PutAsync($"/api/order/{orderId}/push-wms", null);
        var pushDoc = await push.Content.ReadFromJsonAsync<JsonDocument>(Json);
        pushDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, pushDoc.RootElement.ToString());
        var pushed = pushDoc.RootElement.GetProperty("data");
        pushed.GetProperty("status").GetString().Should().Be("processing");
        var outboundId = pushed.GetProperty("wmsOutboundOrderId").GetInt64();
        outboundId.Should().BeGreaterThan(0);

        var outbound = await (await wmsClient.GetAsync($"/api/outbound/{outboundId}"))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        outbound!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        outbound.RootElement.GetProperty("data").GetProperty("omsOrderId").GetInt64().Should().Be(orderId);

        // 3. WMS 真实发货：库存扣减后通过真实 HTTP 回调 OMS。
        var ship = await wmsClient.PutAsync($"/api/outbound/{outboundId}/ship", null);
        var shipDoc = await ship.Content.ReadFromJsonAsync<JsonDocument>(Json);
        shipDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, shipDoc.RootElement.ToString());

        var order = await (await omsClient.GetAsync($"/api/order/{orderId}"))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        var data = order!.RootElement.GetProperty("data");
        data.GetProperty("status").GetString().Should().Be("shipped");
        data.GetProperty("wmsOutboundOrderId").GetInt64().Should().Be(outboundId);

        var outboundAfter = await (await wmsClient.GetAsync($"/api/outbound/{outboundId}"))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        outboundAfter!.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("shipped");
    }

    private sealed class CrossServiceRouter : IHttpClientFactory
    {
        public HttpClient? Oms { get; set; }
        public HttpClient? Wms { get; set; }

        public HttpClient CreateClient(string name) => new(new RoutingHandler(this), disposeHandler: false);

        private sealed class RoutingHandler(CrossServiceRouter owner) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var target = request.RequestUri?.Host == "wms.test" ? owner.Wms : owner.Oms;
                if (target is null) throw new InvalidOperationException("跨服务路由尚未初始化");
                using var clone = new HttpRequestMessage(request.Method,
                    new Uri("http://localhost" + request.RequestUri!.PathAndQuery));
                foreach (var header in request.Headers)
                    clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
                if (request.Content is not null)
                {
                    var body = await request.Content.ReadAsByteArrayAsync(cancellationToken);
                    var content = new ByteArrayContent(body);
                    foreach (var header in request.Content.Headers)
                        content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    clone.Content = content;
                }
                return await target.SendAsync(clone, cancellationToken);
            }
        }
    }

    /// <summary>只承载 WMS 真实 HTTP 管道；独立库、测试认证和 Webhook 路由都注入到此工厂。</summary>
    private sealed class WmsFlowFactory : WebApplicationFactory<WmsProgram>
    {
        private readonly SqliteConnection _connection =
            new($"Data Source=real_oms_wms_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        private readonly IHttpClientFactory _router;

        public WmsFlowFactory(IHttpClientFactory router)
        {
            _connection.Open();
            _router = router;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Test");
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Webhooks:OmsBaseUrl"] = "http://oms.test",
                    ["Webhooks:OmsSecret"] = "oms-webhook-secret-dev",
                    ["Webhooks:FinBaseUrl"] = "",
                    ["Webhooks:CrmBaseUrl"] = "",
                    ["Webhooks:MesBaseUrl"] = "",
                    ["Outbox:WorkerEnabled"] = "false",
                }));
            builder.ConfigureServices(services =>
            {
                var db = services.SingleOrDefault(x => x.ServiceType == typeof(DbContextOptions<WmsDbContext>));
                if (db is not null) services.Remove(db);
                services.AddDbContext<WmsDbContext>(opt => opt.UseSqlite(_connection));
                services.AddAuthentication("Test")
                    .AddScheme<AuthenticationSchemeOptions, WmsTestAuth>("Test", _ => { });
                services.PostConfigure<AuthenticationOptions>(o =>
                {
                    o.DefaultAuthenticateScheme = "Test";
                    o.DefaultChallengeScheme = "Test";
                });
                services.AddSingleton(_router);
                var sp = services.BuildServiceProvider();
                using var scope = sp.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
                context.Database.EnsureCreated();
                WmsDbSeeder.Seed(context);
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) _connection.Dispose();
        }
    }

    private sealed class WmsTestAuth(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].FirstOrDefault() ?? "admin";
            var claims = new[] { new Claim("sub", "1"), new Claim("name", "admin"), new Claim("role", role) };
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")), "Test")));
        }
    }
}
