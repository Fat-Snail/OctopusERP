using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

public class OutboxAdminTests : IClassFixture<WmsTestFactory>
{
    private readonly HttpClient _client;
    private readonly WmsTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public OutboxAdminTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task Admin_CanListDeadAndManuallyRetryOutbox()
    {
        long id;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            var msg = new WmsOutboxMessage
            {
                Target = "FIN", Path = "/api/webhook/wms-cogs",
                PayloadJson = "{\"outboundCode\":\"OUT-OUTBOX-ADMIN\",\"amount\":1}",
                Status = "dead", Attempts = 10, LastError = "人工重试验收",
                NextAttemptAtUtc = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
            };
            db.OutboxMessages.Add(msg);
            await db.SaveChangesAsync();
            id = msg.Id;
        }
        var list = await _client.GetFromJsonAsync<JsonDocument>("/api/outbox?status=dead");
        list!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        list.RootElement.GetProperty("data").EnumerateArray().Any(x => x.GetProperty("id").GetInt64() == id)
            .Should().BeTrue();

        var retry = await _client.PostAsync($"/api/outbox/{id}/retry", null);
        var retryDoc = await retry.Content.ReadFromJsonAsync<JsonDocument>(Json);
        retryDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, retryDoc.RootElement.ToString());
        retryDoc.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("delivered");
        retryDoc.RootElement.GetProperty("data").GetProperty("attempts").GetInt32().Should().Be(1);
        using var verify = _factory.Services.CreateScope();
        var db2 = verify.ServiceProvider.GetRequiredService<WmsDbContext>();
        (await db2.OutboxMessages.SingleAsync(x => x.Id == id)).Status.Should().Be("delivered");
    }
}
