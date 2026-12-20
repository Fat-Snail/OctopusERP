using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusFIN.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

public class ConsolidationTests : IClassFixture<FinTestFactory>
{
    private readonly HttpClient _client;
    private readonly FinTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public ConsolidationTests(FinTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static JsonElement Row(JsonElement root, string code) =>
        root.GetProperty("rows").EnumerateArray().Single(x => x.GetProperty("accountCode").GetString() == code).Clone();

    [Fact]
    public async Task GroupTrialBalance_AppliesAndRemovesElimination_WithoutChangingLedger()
    {
        long periodId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            periodId = await db.Periods.Where(x => x.Status == "open").OrderByDescending(x => x.PeriodId)
                .Select(x => x.PeriodId).FirstAsync();
        }
        var beforeDoc = await _client.GetFromJsonAsync<JsonDocument>($"/api/consolidation/trial-balance/{periodId}");
        beforeDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var before = beforeDoc.RootElement.GetProperty("data");
        before.GetProperty("isBalanced").GetBoolean().Should().BeTrue();
        before.GetProperty("organizationCount").GetInt32().Should().BeGreaterThanOrEqualTo(0);
        var beforeDebit = before.GetProperty("totalDebit").GetDecimal();
        var before6001 = Row(before, "6001").GetProperty("debitTotal").GetDecimal();
        var before6401 = Row(before, "6401").GetProperty("creditTotal").GetDecimal();

        var post = await _client.PostAsJsonAsync("/api/consolidation/eliminations", new
        {
            periodId, debitAccountCode = "6001", creditAccountCode = "6401",
            amount = 100m, memo = $"集团内部交易抵销-{Guid.NewGuid():N}",
        });
        var postDoc = await post.Content.ReadFromJsonAsync<JsonDocument>(Json);
        postDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, postDoc.RootElement.ToString());
        var eliminationId = postDoc.RootElement.GetProperty("data").GetProperty("id").GetInt64();

        var afterDoc = await _client.GetFromJsonAsync<JsonDocument>($"/api/consolidation/trial-balance/{periodId}");
        var after = afterDoc!.RootElement.GetProperty("data");
        after.GetProperty("isBalanced").GetBoolean().Should().BeTrue();
        after.GetProperty("totalDebit").GetDecimal().Should().Be(beforeDebit + 100m);
        after.GetProperty("totalCredit").GetDecimal().Should().Be(after.GetProperty("totalDebit").GetDecimal());
        after.GetProperty("eliminationAmount").GetDecimal().Should().BeGreaterThanOrEqualTo(100m);
        Row(after, "6001").GetProperty("ledgerDebit").GetDecimal().Should().Be(Row(before, "6001").GetProperty("ledgerDebit").GetDecimal());
        Row(after, "6001").GetProperty("eliminationDebit").GetDecimal().Should().BeGreaterThanOrEqualTo(100m);
        Row(after, "6001").GetProperty("debitTotal").GetDecimal().Should().Be(before6001 + 100m);
        Row(after, "6401").GetProperty("eliminationCredit").GetDecimal().Should().BeGreaterThanOrEqualTo(100m);
        Row(after, "6401").GetProperty("creditTotal").GetDecimal().Should().Be(before6401 + 100m);
        after.GetProperty("eliminations").GetArrayLength().Should().BeGreaterThanOrEqualTo(1);

        var list = await _client.GetFromJsonAsync<JsonDocument>(
            $"/api/consolidation/eliminations?periodId={periodId}");
        list!.RootElement.GetProperty("data").EnumerateArray().Any(x => x.GetProperty("id").GetInt64() == eliminationId)
            .Should().BeTrue();

        var delete = await _client.DeleteAsync($"/api/consolidation/eliminations/{eliminationId}");
        (await delete.Content.ReadFromJsonAsync<JsonDocument>(Json))!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var restored = await _client.GetFromJsonAsync<JsonDocument>($"/api/consolidation/trial-balance/{periodId}");
        restored!.RootElement.GetProperty("data").GetProperty("totalDebit").GetDecimal().Should().Be(beforeDebit);
    }
}
