using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OctopusCRM.Api.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace OctopusCRM.Api.Tests;

/// <summary>合同与回款必须真正调用 OA，并把 OA 返回的 approvalId 落库。</summary>
public class ApprovalOaIntegrationTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task ContractAndPaymentSubmit_CallOaWithDistinctTemplates_AndPersistReturnedIds()
    {
        var capture = new CapturingOaHandler();
        using var baseFactory = new CrmTestFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
            b.ConfigureServices(s =>
            {
                s.RemoveAll<IHttpClientFactory>();
                s.AddSingleton<IHttpClientFactory>(new CapturingOaFactory(capture));
            }));
        using var client = factory.CreateClient();
        // 测试认证处理器不依赖真实 JWT，但 OA 下游要求转发当前用户的 Bearer。
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-user-token");
        long contractId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var quote = await db.Quotes.FirstAsync();
            var contract = new CrmContract
            {
                ContractCode = $"CON-OA-{Guid.NewGuid():N}"[..20],
                QuoteId = quote.QuoteId,
                CustomerId = quote.CustomerId,
                Title = "OA 真实审批合同",
                TotalAmount = 196000m,
                Currency = "CNY",
                Status = "draft",
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            };
            db.Contracts.Add(contract);
            await db.SaveChangesAsync();
            contractId = contract.ContractId;
        }

        var submit = await client.PutAsJsonAsync($"/api/contract/{contractId}/submit", new { });
        var submitDoc = await submit.Content.ReadFromJsonAsync<JsonDocument>(Json);
        submitDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var contractOaId = submitDoc.RootElement.GetProperty("data").GetProperty("oaApprovalId").GetInt64();
        contractOaId.Should().Be(424242);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var contract = await db.Contracts.SingleAsync(x => x.ContractId == contractId);
            contract.Status.Should().Be("pending_approval");
            contract.OaApprovalId.Should().Be(424242);
        }

        var payment = await client.PostAsJsonAsync($"/api/contract/{contractId}/payment", new
        {
            amount = 196000m, paymentMethod = "bank", paymentDate = DateTime.UtcNow, bankReference = $"B-{Guid.NewGuid():N}",
        });
        var paymentDoc = await payment.Content.ReadFromJsonAsync<JsonDocument>(Json);
        var paymentId = paymentDoc!.RootElement.GetProperty("data").GetProperty("paymentId").GetInt64();

        var paySubmit = await client.PutAsJsonAsync($"/api/payment/{paymentId}/submit", new { });
        var payDoc = await paySubmit.Content.ReadFromJsonAsync<JsonDocument>(Json);
        payDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        payDoc.RootElement.GetProperty("data").GetProperty("oaApprovalId").GetInt64().Should().Be(424243);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var row = await db.Payments.SingleAsync(x => x.PaymentId == paymentId);
            row.Status.Should().Be("pending_approval");
            row.OaApprovalId.Should().Be(424243);
        }

        capture.Requests.Should().HaveCount(2);
        using var contractBody = JsonDocument.Parse(capture.Requests[0].Body);
        contractBody.RootElement.GetProperty("templateId").GetInt64().Should().Be(54);
        using var paymentBody = JsonDocument.Parse(capture.Requests[1].Body);
        paymentBody.RootElement.GetProperty("templateId").GetInt64().Should().Be(55);
        capture.Requests.Should().OnlyContain(x =>
            x.Path == "/api/approval/submit" && x.HasBearer);
    }

    [Fact]
    public async Task LargePayment_CannotBypassApproval_AndFinFailureLeavesPaymentRetryable()
    {
        using var baseFactory = new CrmTestFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
            b.ConfigureServices(s =>
            {
                s.RemoveAll<IHttpClientFactory>();
                s.AddSingleton<IHttpClientFactory>(new FinUnavailableFactory());
            }));
        using var client = factory.CreateClient();
        long contractId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            contractId = await db.Contracts.Select(x => x.ContractId).FirstAsync();
        }
        var pay = await client.PostAsJsonAsync($"/api/contract/{contractId}/payment", new
        {
            amount = 196000m, paymentMethod = "bank", paymentDate = DateTime.UtcNow,
            bankReference = $"B-FAIL-{Guid.NewGuid():N}",
        });
        var paymentId = (await pay.Content.ReadFromJsonAsync<JsonDocument>(Json))!
            .RootElement.GetProperty("data").GetProperty("paymentId").GetInt64();

        // 未审批的大额回款不能直接确认。
        var blocked = await client.PutAsJsonAsync($"/api/payment/{paymentId}/confirm", new { });
        (await blocked.Content.ReadFromJsonAsync<JsonDocument>(Json))!
            .RootElement.GetProperty("code").GetInt32().Should().Be(400);

        // 提交审批后，FIN 核销失败时本地不得提前变成 confirmed，可再次确认重试。
        await client.PutAsJsonAsync($"/api/payment/{paymentId}/submit", new { });
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var row = await db.Payments.SingleAsync(x => x.PaymentId == paymentId);
            row.Status = "approved";
            await db.SaveChangesAsync();
        }
        var retry = await client.PutAsJsonAsync($"/api/payment/{paymentId}/confirm", new { });
        (await retry.Content.ReadFromJsonAsync<JsonDocument>(Json))!
            .RootElement.GetProperty("code").GetInt32().Should().Be(400);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            (await db.Payments.SingleAsync(x => x.PaymentId == paymentId)).Status.Should().Be("approved");
        }
    }

    private sealed record Captured(string Path, string Body, bool HasBearer);

    private sealed class CapturingOaHandler : HttpMessageHandler
    {
        public List<Captured> Requests { get; } = new();
        private int _nextId = 424241;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new Captured(
                request.RequestUri?.AbsolutePath ?? "", body,
                request.Headers.Authorization?.Scheme == "Bearer"));
            var id = Interlocked.Increment(ref _nextId);
            var payload = new { code = 200, msg = "ok", data = new { approvalId = id } };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class CapturingOaFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class FinUnavailableFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new FinUnavailableHandler(), disposeHandler: false);
    }

    private sealed class FinUnavailableHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsolutePath == "/api/approval/submit")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"code":200,"msg":"ok","data":{"approvalId":424299}}""", Encoding.UTF8, "application/json"),
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            });
        }
    }
}
