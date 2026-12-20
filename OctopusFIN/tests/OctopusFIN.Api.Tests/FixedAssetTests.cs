using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusFIN.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

public class FixedAssetTests : IClassFixture<FinTestFactory>
{
    private readonly HttpClient _client;
    private readonly FinTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public FixedAssetTests(FinTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static async Task<JsonElement> Create(HttpClient client, string no, decimal cost, int life, DateTime acquired, decimal rate)
    {
        var resp = await client.PostAsJsonAsync("/api/fixed-assets", new
        {
            assetNo = no, assetName = $"固定资产-{no}", category = "machine",
            originalCost = cost, residualRate = rate, usefulLifeMonths = life, acquisitionDate = acquired,
        });
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        doc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, doc.RootElement.ToString());
        return doc.RootElement.GetProperty("data").Clone();
    }

    [Fact]
    public async Task Depreciation_StraightLine_IsIdempotentPerPeriod_AndPostsBalancedVoucher()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
        var period = await db.Periods.Where(x => x.Status == "open").OrderByDescending(x => x.PeriodId).FirstAsync();
        (await db.Accounts.AnyAsync(x => x.AccountCode == "1602")).Should().BeTrue();
        var acquired = new DateTime(period.Year, period.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-1);
        var asset = await Create(_client, $"FA-{Guid.NewGuid():N}"[..16], 12000m, 12, acquired, 0.05m);
        var assetId = asset.GetProperty("assetId").GetInt64();
        var annualAsset = await Create(_client, $"FA-{Guid.NewGuid():N}"[..16], 1000m, 1, acquired, 0m);

        var first = await _client.PostAsync($"/api/fixed-assets/depreciate/{period.PeriodId}", null);
        var firstDoc = await first.Content.ReadFromJsonAsync<JsonDocument>(Json);
        firstDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, firstDoc.RootElement.ToString());
        var data = firstDoc.RootElement.GetProperty("data");
        data.GetProperty("assetCount").GetInt32().Should().Be(2);
        data.GetProperty("totalAmount").GetDecimal().Should().Be(1950m);
        var voucherId = data.GetProperty("voucherId").GetInt64();

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<FinDbContext>();
            var a = await verifyDb.FixedAssets.SingleAsync(x => x.AssetId == assetId);
            a.AccumulatedDepreciation.Should().Be(950m);
            a.NetBookValue.Should().Be(11050m);
            var oneYear = await verifyDb.FixedAssets.SingleAsync(x => x.AssetId == annualAsset.GetProperty("assetId").GetInt64());
            oneYear.NetBookValue.Should().Be(0m);
            var voucher = await verifyDb.Vouchers.Include(x => x.Entries).SingleAsync(x => x.VoucherId == voucherId);
            voucher.Status.Should().Be("posted");
            voucher.Source.Should().Be("fixed-asset-depreciation");
            voucher.TotalDebit.Should().Be(1950m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "6602" && x.DebitAmount == 1950m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "1602" && x.CreditAmount == 1950m);
            (await verifyDb.FixedAssetDepreciations.CountAsync(x => x.PeriodId == period.PeriodId)).Should().Be(2);
        }

        var again = await (await _client.PostAsync($"/api/fixed-assets/depreciate/{period.PeriodId}", null))
            .Content.ReadFromJsonAsync<JsonDocument>(Json);
        again!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        again.RootElement.GetProperty("data").GetProperty("voucherId").GetInt64().Should().Be(voucherId);
        using var finalScope = _factory.Services.CreateScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<FinDbContext>();
        (await finalDb.FixedAssetDepreciations.CountAsync(x => x.PeriodId == period.PeriodId)).Should().Be(2);
        (await finalDb.Vouchers.CountAsync(x => x.Source == "fixed-asset-depreciation" && x.SourceRef == period.PeriodCode)).Should().Be(1);
    }

    [Fact]
    public async Task Disposal_ClearsBookValue_PostsGainOrLoss_AndCannotRepeat()
    {
        var acquired = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-1);
        var gainAsset = await Create(_client, $"FA-GAIN-{Guid.NewGuid():N}"[..18], 12000m, 12, acquired, 0.05m);
        var gainId = gainAsset.GetProperty("assetId").GetInt64();
        var lossAsset = await Create(_client, $"FA-LOSS-{Guid.NewGuid():N}"[..18], 5000m, 12, acquired, 0.05m);
        var lossId = lossAsset.GetProperty("assetId").GetInt64();
        using (var setup = _factory.Services.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<FinDbContext>();
            var a = await db.FixedAssets.SingleAsync(x => x.AssetId == gainId);
            a.AccumulatedDepreciation = 2000m; a.NetBookValue = 10000m;
            var b = await db.FixedAssets.SingleAsync(x => x.AssetId == lossId);
            b.AccumulatedDepreciation = 1000m; b.NetBookValue = 4000m;
            await db.SaveChangesAsync();
        }

        var gainResp = await _client.PostAsJsonAsync($"/api/fixed-assets/{gainId}/dispose",
            new { proceeds = 11000m, reason = "出售" });
        var gainDoc = await gainResp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        gainDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, gainDoc.RootElement.ToString());
        var gainVoucherId = gainDoc.RootElement.GetProperty("data").GetProperty("voucherId").GetInt64();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            var voucher = await db.Vouchers.Include(x => x.Entries).SingleAsync(x => x.VoucherId == gainVoucherId);
            voucher.Status.Should().Be("posted");
            voucher.Source.Should().Be("fixed-asset-disposal");
            voucher.TotalDebit.Should().Be(voucher.TotalCredit).And.Be(13000m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "1602" && x.DebitAmount == 2000m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "1002" && x.DebitAmount == 11000m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "1601" && x.CreditAmount == 12000m);
            voucher.Entries.Should().Contain(x => x.AccountCode == "6115" && x.CreditAmount == 1000m);
            var asset = await db.FixedAssets.SingleAsync(x => x.AssetId == gainId);
            asset.Status.Should().Be("disposed");
            asset.DisposalProceeds.Should().Be(11000m);
            asset.DisposalVoucherId.Should().Be(gainVoucherId);
            asset.DisposedAt.Should().NotBeNull();
        }
        var again = await _client.PostAsJsonAsync($"/api/fixed-assets/{gainId}/dispose", new { proceeds = 1m });
        (await again.Content.ReadFromJsonAsync<JsonDocument>(Json))!.RootElement.GetProperty("code").GetInt32().Should().Be(400);

        var lossResp = await _client.PostAsJsonAsync($"/api/fixed-assets/{lossId}/dispose",
            new { proceeds = 3000m, reason = "报废出售" });
        var lossDoc = await lossResp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        lossDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, lossDoc.RootElement.ToString());
        using var finalScope = _factory.Services.CreateScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<FinDbContext>();
        var lossVoucher = await finalDb.Vouchers.Include(x => x.Entries).SingleAsync(
            x => x.VoucherId == lossDoc.RootElement.GetProperty("data").GetProperty("voucherId").GetInt64());
        lossVoucher.Entries.Should().Contain(x => x.AccountCode == "6115" && x.DebitAmount == 1000m);
        lossVoucher.TotalDebit.Should().Be(lossVoucher.TotalCredit);
    }
}
