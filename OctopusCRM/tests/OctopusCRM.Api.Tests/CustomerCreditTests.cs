using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusCRM.Api.Persistence;
using System.Net.Http.Json;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusCRM.Api.Tests;

/// <summary>信用额度占用、冻结拦截、回款释放额度以及审批回调前复核。</summary>
public class CustomerCreditTests : IClassFixture<CrmTestFactory>
{
    private readonly HttpClient _client;
    private readonly CrmTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CustomerCreditTests(CrmTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<long> NewCustomerAndContract(decimal amount, string status = "draft")
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        var now = DateTime.UtcNow;
        var customer = new CrmCustomer
        {
            CustomerCode = $"CR-{Guid.NewGuid():N}"[..16], CustomerName = $"信用测试客户-{Guid.NewGuid():N}",
            Level = "B", Status = "prospect", CreatedBy = 1, CreatedAt = now, UpdatedAt = now,
            CreditStatus = "active",
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var quoteId = await db.Quotes.Select(x => x.QuoteId).FirstAsync();
        db.Contracts.Add(new CrmContract
        {
            ContractCode = $"CON-CR-{Guid.NewGuid():N}"[..20], QuoteId = quoteId, CustomerId = customer.CustomerId,
            Title = "信用测试合同", TotalAmount = amount, Currency = "CNY", Status = status,
            CreatedBy = 1, CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync();
        return customer.CustomerId;
    }

    private static string Sign(string body)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("crm-shared-secret-dev"));
        return "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    }

    [Fact]
    public async Task CreditLimit_BlocksOverLimitSubmit_AndConfirmedPaymentsReleaseExposure()
    {
        var customerId = await NewCustomerAndContract(60000m);
        long firstContractId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            firstContractId = await db.Contracts.Where(x => x.CustomerId == customerId).Select(x => x.ContractId).SingleAsync();
        }
        var set = await _client.PutAsJsonAsync($"/api/customer/{customerId}/credit",
            new { creditLimit = 100000m, creditStatus = "active", reason = "首次授信 10 万" });
        var setDoc = await set.Content.ReadFromJsonAsync<JsonDocument>(Json);
        setDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, setDoc.RootElement.ToString());
        setDoc.RootElement.GetProperty("data").GetProperty("availableAmount").GetDecimal().Should().Be(100000m);

        var submit = await _client.PutAsJsonAsync($"/api/contract/{firstContractId}/submit", new { });
        var submitDoc = await submit.Content.ReadFromJsonAsync<JsonDocument>(Json);
        submitDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var oaId = submitDoc.RootElement.GetProperty("data").GetProperty("oaApprovalId").GetInt64();

        var secondCustomerContract = await AddContract(customerId, 50000m);
        var over = await _client.PutAsJsonAsync($"/api/contract/{secondCustomerContract}/submit", new { });
        var overDoc = await over.Content.ReadFromJsonAsync<JsonDocument>(Json);
        overDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        overDoc.RootElement.GetProperty("msg").GetString().Should().Contain("信用额度不足");

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            db.Payments.Add(new CrmPayment
            {
                ContractId = firstContractId, Amount = 50000m, PaymentDate = DateTime.UtcNow,
                PaymentType = "balance", Status = "confirmed", CreatedBy = 1, CreatedAt = DateTime.UtcNow,
                BankReference = $"CREDIT-{Guid.NewGuid():N}",
            });
            await db.SaveChangesAsync();
        }
        var credit = await _client.GetFromJsonAsync<JsonDocument>($"/api/customer/{customerId}/credit");
        credit!.RootElement.GetProperty("data").GetProperty("usedAmount").GetDecimal().Should().Be(10000m);
        var retry = await _client.PutAsJsonAsync($"/api/contract/{secondCustomerContract}/submit", new { });
        var retryDoc = await retry.Content.ReadFromJsonAsync<JsonDocument>(Json);
        retryDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, retryDoc.RootElement.ToString());

        using var auditScope = _factory.Services.CreateScope();
        var auditDb = auditScope.ServiceProvider.GetRequiredService<CrmDbContext>();
        auditDb.CustomerAccessLogs.Should().Contain(x => x.CustomerId == customerId && x.Action == "credit_change"
            && x.Reason == "首次授信 10 万");
    }

    [Fact]
    public async Task CreditHold_BlocksSubmit_AndApprovalCallbackRechecksCredit()
    {
        var customerId = await NewCustomerAndContract(60000m);
        long contractId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            contractId = await db.Contracts.Where(x => x.CustomerId == customerId).Select(x => x.ContractId).SingleAsync();
        }
        await _client.PutAsJsonAsync($"/api/customer/{customerId}/credit",
            new { creditLimit = 100000m, creditStatus = "active", reason = "测试授信" });
        var submit = await (await _client.PutAsJsonAsync($"/api/contract/{contractId}/submit", new { }))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        submit!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var oaId = submit.RootElement.GetProperty("data").GetProperty("oaApprovalId").GetInt64();

        var hold = await _client.PutAsJsonAsync($"/api/customer/{customerId}/credit",
            new { creditLimit = 100000m, creditStatus = "hold", reason = "逾期，暂停赊销" });
        hold.IsSuccessStatusCode.Should().BeTrue();
        var second = await AddContract(customerId, 1000m);
        var blocked = await (await _client.PutAsJsonAsync($"/api/contract/{second}/submit", new { }))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        blocked!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        blocked.RootElement.GetProperty("msg").GetString().Should().Contain("冻结");

        var body = $$"""{"oaApprovalId":{{oaId}},"approved":true,"comment":"同意"}""";
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/approval-callback")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("X-Crm-Signature", Sign(body));
        await _client.SendAsync(req);
        using var checkScope = _factory.Services.CreateScope();
        var db2 = checkScope.ServiceProvider.GetRequiredService<CrmDbContext>();
        var contract = await db2.Contracts.SingleAsync(x => x.ContractId == contractId);
        contract.Status.Should().Be("draft", "审批后信用复核未通过，合同不能激活");
        contract.Remark.Should().Contain("信用复核未通过");
        contract.OaApprovalId.Should().BeNull();
    }

    [Fact]
    public async Task OrdinarySalesCannotChangeCreditLimit()
    {
        var customerId = await NewCustomerAndContract(1000m);
        using var req = new HttpRequestMessage(HttpMethod.Put, $"/api/customer/{customerId}/credit")
        {
            Content = JsonContent.Create(new { creditLimit = 999999m, creditStatus = "active", reason = "越权提额" }),
        };
        req.Headers.Add("X-Test-Role", "editor");
        var resp = await _client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private async Task<long> AddContract(long customerId, decimal amount)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        var quoteId = await db.Quotes.Select(x => x.QuoteId).FirstAsync();
        var contract = new CrmContract
        {
            ContractCode = $"CON-CR-{Guid.NewGuid():N}"[..20], QuoteId = quoteId, CustomerId = customerId,
            Title = "追加信用测试合同", TotalAmount = amount, Currency = "CNY", Status = "draft",
            CreatedBy = 1, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        db.Contracts.Add(contract);
        await db.SaveChangesAsync();
        return contract.ContractId;
    }
}
