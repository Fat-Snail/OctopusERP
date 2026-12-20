using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusFIN.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

public class InventoryPostingTests : IClassFixture<FinTestFactory>
{
    private readonly HttpClient _client;
    private readonly FinTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public InventoryPostingTests(FinTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task WmsCogs_PostsBalancedVoucher_AndDuplicateEventIsIdempotent()
    {
        var outboundCode = $"OUT-COGS-{Guid.NewGuid():N}";
        var first = await _client.PostAsJsonAsync("/api/webhook/wms-cogs",
            new { outboundCode, amount = 250.5m });
        var firstDoc = await first.Content.ReadFromJsonAsync<JsonDocument>(Json);
        firstDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, firstDoc.RootElement.ToString());
        var voucherId = firstDoc.RootElement.GetProperty("data").GetProperty("voucherId").GetInt64();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            var voucher = await db.Vouchers.Include(x => x.Entries).SingleAsync(x => x.VoucherId == voucherId);
            voucher.Status.Should().Be("posted");
            voucher.Source.Should().Be("wms-cogs");
            voucher.SourceRef.Should().Be(outboundCode);
            voucher.TotalDebit.Should().Be(250.5m);
            voucher.Entries.Sum(x => x.DebitAmount).Should().Be(250.5m);
            voucher.Entries.Sum(x => x.CreditAmount).Should().Be(250.5m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "6401" && x.DebitAmount == 250.5m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "1405" && x.CreditAmount == 250.5m);
        }

        var again = await (await _client.PostAsJsonAsync("/api/webhook/wms-cogs",
            new { outboundCode, amount = 250.5m })).Content.ReadFromJsonAsync<JsonDocument>(Json);
        again!.RootElement.GetProperty("data").GetProperty("voucherId").GetInt64().Should().Be(voucherId);
        using var scope2 = _factory.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<FinDbContext>();
        db2.Vouchers.Count(x => x.Source == "wms-cogs" && x.SourceRef == outboundCode).Should().Be(1);
    }

    [Fact]
    public async Task WmsReturnCogs_ReversesCost_AndIsIdempotent()
    {
        var rmaNo = $"RMA-COGS-{Guid.NewGuid():N}";
        var first = await _client.PostAsJsonAsync("/api/webhook/wms-return-cogs", new { rmaNo, amount = 12.5m });
        var firstDoc = await first.Content.ReadFromJsonAsync<JsonDocument>(Json);
        firstDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, firstDoc.RootElement.ToString());
        var voucherId = firstDoc.RootElement.GetProperty("data").GetProperty("voucherId").GetInt64();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            var voucher = await db.Vouchers.Include(x => x.Entries).SingleAsync(x => x.VoucherId == voucherId);
            voucher.Status.Should().Be("posted");
            voucher.Source.Should().Be("wms-return-cogs");
            voucher.SourceRef.Should().Be(rmaNo);
            voucher.Entries.Should().Contain(x => x.AccountCode == "1405" && x.DebitAmount == 12.5m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "6401" && x.CreditAmount == 12.5m);
        }
        var again = await (await _client.PostAsJsonAsync("/api/webhook/wms-return-cogs", new { rmaNo, amount = 12.5m }))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        again!.RootElement.GetProperty("data").GetProperty("voucherId").GetInt64().Should().Be(voucherId);
        using var scope2 = _factory.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<FinDbContext>();
        db2.Vouchers.Count(x => x.Source == "wms-return-cogs" && x.SourceRef == rmaNo).Should().Be(1);
    }
}
