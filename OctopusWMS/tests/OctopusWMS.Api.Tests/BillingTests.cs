using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusWMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusWMS.Api.Tests;

/// <summary>CB-33 仓储计费引擎：费率、计费事件幂等、出账归集、FIN 过账。</summary>
public class BillingTests : IClassFixture<WmsTestFactory>
{
    private readonly WmsTestFactory _factory;
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public BillingTests(WmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<(int Code, JsonElement Data)> Read(HttpResponseMessage resp)
    {
        var doc = (await resp.Content.ReadFromJsonAsync<JsonDocument>(_json))!;
        return (doc.RootElement.GetProperty("code").GetInt32(), doc.RootElement.GetProperty("data"));
    }

    [Fact]
    public async Task Seed_HasRulesAndBill()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        db.BillingRules.Count().Should().BeGreaterThanOrEqualTo(7);
        db.BillingBills.Any(x => x.BillNo == "BILL-DEMO-0001" && x.Items.Count == 2).Should().BeTrue();
    }

    [Fact]
    public async Task Rules_ReturnsAllFeeTypes()
    {
        var (code, data) = await Read(await _client.GetAsync("/api/billing/rules"));
        code.Should().Be(200);
        var rows = data.GetProperty("rows").EnumerateArray().ToList();
        rows.Select(x => x.GetProperty("feeType").GetString()).Distinct().Count().Should().BeGreaterThanOrEqualTo(7);
    }

    [Fact]
    public async Task CalculateStorage_IsIdempotent()
    {
        var req = new { from = DateTime.UtcNow.AddDays(-30), to = DateTime.UtcNow };
        var (code1, _) = await Read(await _client.PostAsJsonAsync("/api/billing/calculate/storage", req));
        var (code2, _) = await Read(await _client.PostAsJsonAsync("/api/billing/calculate/storage", req));
        code1.Should().Be(200);
        code2.Should().Be(200);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        // 幂等：两次计算只产生一条「通用仓租」事件（STORAGE-0- 前缀）；
        // 端到端链路自带 3 条 STORAGE-{仓}-{ChainKey} 事件，不应被破坏或重复。
        db.ChargeEvents.Count(x => x.FeeType == "storage" && x.RefType == "INVENTORY" && x.RefNo.StartsWith("STORAGE-0-"))
            .Should().Be(1, "同一期间重复计算必须幂等");
        db.ChargeEvents.Count(x => x.FeeType == "storage" && x.RefType == "INVENTORY" && x.RefNo.Contains("-CB-"))
            .Should().BeGreaterThanOrEqualTo(3, "端到端链路应各有仓租事件可追溯");
    }

    [Fact]
    public async Task GenerateBill_AggregatesEvents_AndPost()
    {
        // 先登记一笔出库操作费
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
        var outbound = db.OutboundOrders.First();

        var (calcCode, _) = await Read(await _client.PostAsync($"/api/billing/calculate/outbound/{outbound.OutboundId}", null));
        calcCode.Should().Be(200);

        var billNo = $"BILL-TEST-{Guid.NewGuid():N}";
        var (code, bill) = await Read(await _client.PostAsJsonAsync("/api/billing/bills", new
        {
            billNo, from = DateTime.UtcNow.AddDays(-31), to = DateTime.UtcNow.AddDays(1),
        }));
        code.Should().Be(200);
        bill.GetProperty("items").EnumerateArray().Should().NotBeEmpty();
        bill.GetProperty("totalBaseAmount").GetDecimal().Should().BeGreaterThan(0);

        var id = bill.GetProperty("billId").GetInt64();
        var (postCode, _) = await Read(await _client.PostAsJsonAsync($"/api/billing/bills/{id}/post", new { voucherNo = "FIN-TEST-001" }));
        postCode.Should().Be(200);
        db.BillingBills.First(x => x.BillId == id).Status.Should().Be("posted");
    }

    [Fact]
    public async Task RejectsInvalidRuleType()
    {
        var (code, _) = await Read(await _client.PostAsJsonAsync("/api/billing/rules", new
        {
            ruleName = "bad", feeType = "unknown", chargeBasis = "piece", unitPrice = 1m,
        }));
        code.Should().Be(400);
    }
}
