extern alias WmsApi;

using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OctopusCRM.Api.Persistence;
using OctopusCRM.Api.Services;
using System.Security.Claims;
using System.Text.Encodings.Web;
using WmsApi::OctopusWMS.Api.Persistence;
using WmsProgram = WmsApi::Program;

namespace OctopusCRM.Api.Tests;

/// <summary>CRM 合同激活 → 持久发件箱 → 真实 WMS 预占；两个独立 Program / 数据库 / HTTP HMAC 管道。</summary>
public class RealCrmWmsFlowTests
{
    [Fact]
    public async Task ContractExecute_DispatchesOutbox_ToRealWms_AndLocksInventory()
    {
        var router = new CrmWmsRouter();
        using var crmBase = new CrmTestFactory();
        using var crmFactory = crmBase.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Webhooks:WmsBaseUrl"] = "http://wms.test",
                    ["Webhooks:WmsSecret"] = "wms-shared-secret-dev",
                    ["Outbox:WorkerEnabled"] = "false",
                }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(router);
            });
        });
        using var wmsFactory = new WmsFlowFactory(router);
        using var wmsClient = wmsFactory.CreateClient();
        router.Wms = wmsClient;

        long productId;
        string productName;
        decimal baseline;
        using (var scope = wmsFactory.Services.CreateScope())
        {
            var wms = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var inv = await wms.Inventories.OrderBy(x => x.InventoryId)
                .FirstAsync(x => x.PlmProductId != null && x.Quantity - x.LockedQuantity > 2m);
            productId = inv.PlmProductId!.Value;
            productName = inv.ProductName;
            baseline = await wms.Inventories.Where(x => x.PlmProductId == productId).SumAsync(x => x.LockedQuantity);
        }

        long contractId;
        using (var scope = crmFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var quote = await db.Quotes.FirstAsync();
            var customer = await db.Customers.FirstAsync(x => x.CustomerId == quote.CustomerId);
            customer.IndustryType = "制造";
            var contract = new CrmContract
            {
                ContractCode = $"CT-REAL-{Guid.NewGuid():N}"[..24], QuoteId = quote.QuoteId,
                CustomerId = customer.CustomerId, Title = "CRM→WMS 真实预占合同",
                TotalAmount = 200m, Status = "pending_approval", CreatedBy = 1,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            };
            db.Contracts.Add(contract);
            await db.SaveChangesAsync();
            db.ContractItems.Add(new CrmContractItem
            {
                ContractId = contract.ContractId, PlmProductId = productId, ProductName = productName,
                Quantity = 2m, UnitPrice = 100m, Amount = 200m,
            });
            await db.SaveChangesAsync();
            contractId = contract.ContractId;
        }

        using (var scope = crmFactory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<ContractService>();
            (await svc.ExecuteAsync(contractId)).Should().BeNull();
            var outbox = scope.ServiceProvider.GetRequiredService<CrmOutboxService>();
            (await outbox.DispatchDueAsync()).Should().BeGreaterThanOrEqualTo(1);
        }

        using (var scope = crmFactory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var msg = await db.OutboxMessages.SingleAsync(x => x.Path == "/api/webhook/reserve-stock"
                && x.PayloadJson.Contains($"\"CrmContractId\":{contractId}"));
            msg.Status.Should().Be("delivered");
            msg.LastError.Should().BeNull();
        }
        using (var scope = wmsFactory.Services.CreateScope())
        {
            var wms = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            (await wms.Inventories.Where(x => x.PlmProductId == productId).SumAsync(x => x.LockedQuantity))
                .Should().Be(baseline + 2m, "真实 WMS 应按合同商品数量只锁一次");
            (await wms.StockReservations.AnyAsync(x => x.CrmContractId == contractId)).Should().BeTrue();
        }
    }

    private sealed class CrmWmsRouter : IHttpClientFactory
    {
        public HttpClient? Wms { get; set; }
        public HttpClient CreateClient(string name) => new(new RouteHandler(this), disposeHandler: false);

        private sealed class RouteHandler(CrmWmsRouter owner) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (request.RequestUri?.Host != "wms.test") throw new InvalidOperationException("未预期的目标主机");
                var target = owner.Wms ?? throw new InvalidOperationException("WMS 路由尚未初始化");
                using var clone = new HttpRequestMessage(request.Method,
                    new Uri("http://localhost" + request.RequestUri.PathAndQuery));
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

    private sealed class WmsFlowFactory : WebApplicationFactory<WmsProgram>
    {
        private readonly SqliteConnection _connection =
            new($"Data Source=real_crm_wms_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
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
                    ["WmsSync:SharedSecret"] = "wms-shared-secret-dev",
                    ["Webhooks:OmsBaseUrl"] = "",
                    ["Webhooks:FinBaseUrl"] = "",
                    ["Webhooks:CrmBaseUrl"] = "",
                    ["Webhooks:MesBaseUrl"] = "",
                    ["Outbox:WorkerEnabled"] = "false",
                }));
            builder.ConfigureServices(services =>
            {
                var descriptor = services.SingleOrDefault(x => x.ServiceType == typeof(DbContextOptions<WmsDbContext>));
                if (descriptor is not null) services.Remove(descriptor);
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
            var claims = new[] { new Claim("sub", "1"), new Claim("name", "admin"), new Claim("role", "admin") };
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")), "Test")));
        }
    }
}
