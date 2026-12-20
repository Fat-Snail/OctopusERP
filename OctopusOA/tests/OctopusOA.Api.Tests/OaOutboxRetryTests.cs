using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OctopusOA.Api.Persistence;
using OctopusOA.Api.Services;
using System.Net;
using System.Text;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace OctopusOA.Api.Tests;

public class OaOutboxRetryTests : IClassFixture<OATestFactory>
{
    private readonly OATestFactory _factory;
    public OaOutboxRetryTests(OATestFactory factory) => _factory = factory;

    [Fact]
    public async Task Admin_CanListDeadAndManuallyRetryOutbox()
    {
        var handler = new SwitchHandler();
        using var derived = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Outbox:WorkerEnabled", "false");
            b.UseSetting("Webhooks:WmsBaseUrl", "http://wms.test");
            b.UseSetting("Webhooks:WmsSecret", "wms-shared-secret-dev");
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
            var db = scope.ServiceProvider.GetRequiredService<OaDbContext>();
            var msg = await new OaOutboxService(db, new WebhookSender(new SingleFactory(handler),
                    new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Webhooks:WmsBaseUrl"] = "http://wms.test",
                        ["Webhooks:WmsSecret"] = "wms-shared-secret-dev",
                    }).Build(), NullLogger<WebhookSender>.Instance))
                .EnqueueAsync("WMS", "/api/webhook/purchase-order-approved", new { mesPurchaseOrderId = 321 });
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

    [Fact]
    public async Task LegacyApproval_Approved_EnqueuesCrmAndMesCallbacks()
    {
        using var client = _factory.CreateClient();
        var title = $"发件箱审批验收-{Guid.NewGuid():N}";
        var submit = await client.PostAsJsonAsync("/api/approval/submit", new
        {
            TemplateId = 1, Title = title, FormData = """{"leaveType":"annual","days":1,"reason":"发件箱验收"}""",
        });
        var submitDoc = await submit.Content.ReadFromJsonAsync<JsonDocument>();
        submitDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, submitDoc.RootElement.ToString());
        var approvalId = submitDoc.RootElement.GetProperty("data").GetProperty("approvalId").GetInt64();
        for (var i = 0; i < 2; i++)
            (await client.PutAsJsonAsync($"/api/approval/{approvalId}/approve", new { Comment = "同意" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OaDbContext>();
        var rows = db.OutboxMessages.ToList().Where(x => x.PayloadJson.Contains($"\"OaApprovalId\":{approvalId}"))
            .ToList();
        rows.Should().Contain(x => x.Target == "CRM" && x.Path == "/api/approval-callback"
            && x.PayloadJson.Contains("\"Approved\":true"));
        rows.Should().Contain(x => x.Target == "MES" && x.Path == "/api/webhook/approval-callback"
            && x.PayloadJson.Contains("\"Approved\":true"));
        rows.Should().OnlyContain(x => x.Status == "pending");
    }

    [Fact]
    public async Task FailedPurchaseCallback_IsPersistedAndRetried()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OaDbContext>();
        var handler = new SwitchHandler { Fail = true };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Webhooks:WmsBaseUrl"] = "http://wms.test",
            ["Webhooks:WmsSecret"] = "wms-shared-secret-dev",
        }).Build();
        var sender = new WebhookSender(new SingleFactory(handler), config, NullLogger<WebhookSender>.Instance);
        var outbox = new OaOutboxService(db, sender);
        var message = await outbox.EnqueueAsync("WMS", "/api/webhook/purchase-order-approved", new { mesPurchaseOrderId = 99 });

        (await outbox.TryDeliverAsync(message)).Should().BeFalse();
        db.OutboxMessages.Single(x => x.Id == message.Id).Status.Should().Be("pending");
        message.Attempts.Should().Be(1);
        message.LastError.Should().NotBeNullOrWhiteSpace();

        handler.Fail = false;
        (await outbox.TryDeliverAsync(message)).Should().BeTrue();
        db.OutboxMessages.Single(x => x.Id == message.Id).Status.Should().Be("delivered");
        handler.Requests.Should().Be(2);
    }

    private sealed class SingleFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class SwitchHandler : HttpMessageHandler
    {
        public bool Fail { get; set; }
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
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
