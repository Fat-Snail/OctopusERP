using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OctopusCRM.Api.Persistence;
using OctopusCRM.Api.Services;
using System.Net;
using System.Text;
using System.Text.Json;

namespace OctopusCRM.Api.Tests;

public class CrmOutboxTests : IClassFixture<CrmTestFactory>
{
    private readonly CrmTestFactory _factory;
    public CrmOutboxTests(CrmTestFactory factory) => _factory = factory;

    [Fact]
    public async Task ContractExecute_QueuesWmsReservation_AndGarmentMesOrder()
    {
        long contractId;
        using (var setup = _factory.Services.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<CrmDbContext>();
            var quote = await db.Quotes.FirstAsync();
            var customer = await db.Customers.FirstAsync(x => x.CustomerId == quote.CustomerId);
            customer.IndustryType = "服装";
            var contract = new CrmContract
            {
                ContractCode = $"CT-OBX-{Guid.NewGuid():N}"[..24], QuoteId = quote.QuoteId,
                CustomerId = customer.CustomerId, Title = "发件箱验收服装合同",
                TotalAmount = 1000m, Status = "pending_approval", CustomerOrderNo = $"STYLE-{Guid.NewGuid():N}"[..20],
                CreatedBy = 1, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            };
            db.Contracts.Add(contract);
            await db.SaveChangesAsync();
            db.ContractItems.Add(new CrmContractItem
            {
                ContractId = contract.ContractId, PlmProductId = 1, ProductName = "发件箱验收款",
                Quantity = 10m, UnitPrice = 100m, Amount = 1000m,
            });
            await db.SaveChangesAsync();
            contractId = contract.ContractId;
        }
        using (var scope = _factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<ContractService>();
            (await svc.ExecuteAsync(contractId)).Should().BeNull();
        }
        using var verify = _factory.Services.CreateScope();
        var db2 = verify.ServiceProvider.GetRequiredService<CrmDbContext>();
        var rows = await db2.OutboxMessages.ToListAsync();
        rows.Should().Contain(x => x.Target == "WMS" && x.Path == "/api/webhook/reserve-stock"
            && x.PayloadJson.Contains($"\"CrmContractId\":{contractId}") && x.Status == "pending");
        rows.Should().Contain(x => x.Target == "MES" && x.Path == "/api/webhook/garment-order-created"
            && x.PayloadJson.Contains($"\"ContractId\":{contractId}") && x.Status == "pending");
    }

    [Fact]
    public async Task FailedCrmOutboxDelivery_IsPersistedAndCanBeRetried()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        var handler = new SwitchHandler { Fail = true };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Webhooks:WmsBaseUrl"] = "http://wms.test",
            ["Webhooks:WmsSecret"] = "wms-shared-secret-dev",
        }).Build();
        var sender = new WebhookSender(new SingleFactory(handler), config, NullLogger<WebhookSender>.Instance);
        var outbox = new CrmOutboxService(db, sender);
        var message = outbox.Add("WMS", "/api/webhook/reserve-stock", new { CrmContractId = 999, Items = Array.Empty<object>() });
        await db.SaveChangesAsync();

        (await outbox.TryDeliverAsync(message)).Should().BeFalse();
        (await db.OutboxMessages.SingleAsync(x => x.Id == message.Id)).Status.Should().Be("pending");
        message.Attempts.Should().Be(1);
        message.LastError.Should().NotBeNullOrWhiteSpace();

        handler.Fail = false;
        (await outbox.TryDeliverAsync(message)).Should().BeTrue();
        (await db.OutboxMessages.SingleAsync(x => x.Id == message.Id)).Status.Should().Be("delivered");
        handler.Requests.Should().Be(2);
    }

    [Fact]
    public async Task FinFailure_QueuesPaymentOnce_AndDeliveryConfirmsPayment()
    {
        var handler = new SwitchHandler { Fail = true };
        using var derived = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Outbox:WorkerEnabled", "false");
            b.ConfigureServices(s =>
            {
                s.RemoveAll<IHttpClientFactory>();
                s.AddSingleton<IHttpClientFactory>(new SingleFactory(handler));
            });
        });
        long paymentId;
        using (var setup = derived.Services.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<CrmDbContext>();
            var contractId = await db.Contracts.Select(x => x.ContractId).FirstAsync();
            var payment = new CrmPayment
            {
                ContractId = contractId, Amount = 100m, PaymentMethod = "bank",
                BankReference = $"FIN-RETRY-{Guid.NewGuid():N}", Status = "pending",
                CreatedBy = 1, CreatedAt = DateTime.UtcNow,
            };
            db.Payments.Add(payment);
            await db.SaveChangesAsync();
            paymentId = payment.PaymentId;
        }
        using (var scope = derived.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<PaymentService>();
            (await svc.ConfirmAsync(paymentId)).Should().Contain("自动重试");
            (await svc.ConfirmAsync(paymentId)).Should().Contain("自动重试", "重复确认不应重复排队");
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            (await db.Payments.SingleAsync(x => x.PaymentId == paymentId)).Status.Should().Be("pending");
            (await db.OutboxMessages.CountAsync(x => x.Status == "pending" && x.Target == "FIN"
                && x.PayloadJson.Contains($"\"crmPaymentId\":{paymentId}"))).Should().Be(1);
        }

        handler.Fail = false;
        using (var retry = derived.Services.CreateScope())
        {
            var outbox = retry.ServiceProvider.GetRequiredService<CrmOutboxService>();
            (await outbox.DispatchDueAsync()).Should().BeGreaterThanOrEqualTo(1);
            var db = retry.ServiceProvider.GetRequiredService<CrmDbContext>();
            (await db.Payments.SingleAsync(x => x.PaymentId == paymentId)).Status.Should().Be("confirmed");
            (await db.OutboxMessages.SingleAsync(x => x.Path == "/api/webhook/crm/payment-received"
                && x.PayloadJson.Contains($"\"crmPaymentId\":{paymentId}"))).Status.Should().Be("delivered");
        }
    }

    [Fact]
    public async Task Admin_CanListDeadAndManuallyRetryOutbox()
    {
        var handler = new SwitchHandler();
        using var derived = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Outbox:WorkerEnabled", "false");
            b.ConfigureServices(s =>
            {
                s.RemoveAll<IHttpClientFactory>();
                s.AddSingleton<IHttpClientFactory>(new SingleFactory(handler));
            });
        });
        using var client = derived.CreateClient();
        long id;
        using (var scope = derived.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var sender = new WebhookSender(new SingleFactory(handler),
                new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Webhooks:WmsBaseUrl"] = "http://wms.test",
                    ["Webhooks:WmsSecret"] = "wms-shared-secret-dev",
                }).Build(), NullLogger<WebhookSender>.Instance);
            var msg = new CrmOutboxService(db, sender).Add("WMS", "/api/webhook/reserve-stock",
                new { CrmContractId = 777, Items = Array.Empty<object>() });
            msg.Status = "dead"; msg.Attempts = 10; msg.LastError = "人工重试验收";
            await db.SaveChangesAsync();
            id = msg.Id;
        }
        var list = await client.GetFromJsonAsync<JsonDocument>("/api/outbox?status=dead");
        list!.RootElement.GetProperty("code").GetInt32().Should().Be(200, list.RootElement.ToString());
        list.RootElement.GetProperty("data").EnumerateArray().Any(x => x.GetProperty("id").GetInt64() == id)
            .Should().BeTrue();
        var retry = await client.PostAsync($"/api/outbox/{id}/retry", null);
        var retryDoc = await retry.Content.ReadFromJsonAsync<JsonDocument>();
        retryDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, retryDoc.RootElement.ToString());
        retryDoc.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("delivered");
        retryDoc.RootElement.GetProperty("data").GetProperty("attempts").GetInt32().Should().Be(1);
    }

    private sealed class SingleFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class SwitchHandler : HttpMessageHandler
    {
        public bool Fail { get; set; }
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            return Task.FromResult(Fail
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"code":200,"msg":"ok","data":{}}""", Encoding.UTF8, "application/json"),
                });
        }
    }
}
