using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OctopusFIN.Api.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

/// <summary>
/// WMS 等上游只能关联已经真实存在且已过账的 FIN 凭证，
/// 不允许把本地“已过账”标记建立在一个财务并不存在的凭证号上。
/// </summary>
public class InternalVoucherConfirmationTests
{
    private const string Secret = "internal-voucher-test-secret";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static (Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Factory, HttpClient Client)
        Create()
    {
        var baseFactory = new FinTestFactory();
        var factory = baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Webhooks:FinSecret"] = Secret })));
        return (factory, factory.CreateClient());
    }

    private static async Task<HttpResponseMessage> PostSigned(HttpClient client, object payload, string secret = Secret)
    {
        var body = JsonSerializer.Serialize(payload);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/internal/vouchers")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("X-Fin-Signature",
            "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant());
        return await client.SendAsync(req);
    }

    [Fact]
    public async Task Confirm_ExistingPostedVoucher_ReturnsIt()
    {
        var (factory, client) = Create();
        using var _ = factory;
        using var __ = client;
        string voucherNo;
        decimal amount;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            var voucher = await db.Vouchers.FirstAsync(x => x.Status == "posted");
            voucherNo = voucher.VoucherNo;
            amount = voucher.TotalDebit;
        }

        var resp = await PostSigned(client, new
        {
            voucherNo, refType = "FEE", refNo = "BILL-TEST", currency = "USD",
            originalAmount = 100m, baseCurrency = "CNY", baseAmount = amount,
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        doc.RootElement.GetProperty("data").GetProperty("voucherNo").GetString().Should().Be(voucherNo);
    }

    [Fact]
    public async Task Confirm_UnknownOrUnpostedVoucher_IsRejected()
    {
        var (factory, client) = Create();
        using var _ = factory;
        using var __ = client;

        var unknown = await PostSigned(client, new
        {
            voucherNo = "FIN-NOT-EXIST-" + Guid.NewGuid(), baseAmount = 1m, refType = "FEE", refNo = "X",
        });
        var unknownDoc = await unknown.Content.ReadFromJsonAsync<JsonDocument>(Json);
        unknownDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);

        string draftNo;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            var draft = await db.Vouchers.FirstAsync(x => x.Status == "posted");
            draftNo = draft.VoucherNo;
            draft.Status = "draft";
            draft.PostedAt = null;
            await db.SaveChangesAsync();
        }
        var draftResp = await PostSigned(client, new
        {
            voucherNo = draftNo, baseAmount = 1m, refType = "FEE", refNo = "X",
        });
        var draftDoc = await draftResp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        draftDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        draftDoc.RootElement.GetProperty("msg").GetString().Should().Contain("未过账");
    }

    [Fact]
    public async Task Confirm_InvalidSignature_IsRejected()
    {
        var (factory, client) = Create();
        using var _ = factory;
        using var __ = client;
        var resp = await PostSigned(client, new { voucherNo = "any", baseAmount = 1m }, "wrong-secret");
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
