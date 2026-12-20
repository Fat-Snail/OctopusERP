using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OctopusMES.Api.Persistence;
using OctopusMES.Api.Services;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace OctopusMES.Api.Tests;

public class MesOutboxAdminTests : IClassFixture<MesTestFactory>
{
    private readonly MesTestFactory _factory;
    public MesOutboxAdminTests(MesTestFactory factory) => _factory = factory;

    [Fact]
    public async Task Admin_CanListDeadWorkOrderEvent_AndRetryToDelivered()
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
            var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();
            var outbox = scope.ServiceProvider.GetRequiredService<MesOutboxService>();
            var message = outbox.Add("WMS", "/api/webhook/receive-goods", new { MesWorkOrderId = 5001 });
            message.Status = "dead"; message.Attempts = 10; message.LastError = "人工重试验收";
            await db.SaveChangesAsync();
            id = message.Id;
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
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"code":200,"msg":"ok","data":{}}""", Encoding.UTF8, "application/json"),
            });
    }
}
