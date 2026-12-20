using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusOMS.Api.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusOMS.Api.Tests;

public class AfterSaleFinanceTests : IClassFixture<OmsTestFactory>
{
    private readonly HttpClient _client;
    private readonly OmsTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public AfterSaleFinanceTests(OmsTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task CompletedRefund_CallsFin_AndPersistsReturnedVoucherNumber()
    {
        var orders = await _client.GetFromJsonAsync<JsonDocument>("/api/order");
        var order = orders!.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray()
            .First(x => x.GetProperty("status").GetString() == "paid" || x.GetProperty("status").GetString() == "processing");
        var orderId = order.GetProperty("orderId").GetInt64();

        var create = await _client.PostAsJsonAsync("/api/after-sale", new
        {
            orderId, type = "refund", amount = 1m, reason = "财务凭证自动回写验收", note = "",
        });
        var createDoc = await create.Content.ReadFromJsonAsync<JsonDocument>(Json);
        var afterSaleId = createDoc!.RootElement.GetProperty("data").GetProperty("afterSaleId").GetInt64();
        await _client.PutAsJsonAsync($"/api/after-sale/{afterSaleId}/approve", new { note = "同意" });
        await _client.PutAsJsonAsync($"/api/after-sale/{afterSaleId}/process", new { note = "退款处理" });
        var complete = await _client.PutAsJsonAsync($"/api/after-sale/{afterSaleId}/complete", new { note = "已退" });
        var completeDoc = await complete.Content.ReadFromJsonAsync<JsonDocument>(Json);
        completeDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, completeDoc.RootElement.ToString());
        completeDoc.RootElement.GetProperty("data").GetProperty("financeVoucherNo").GetString()
            .Should().Be("V-OMS-REFUND-STUB");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
        var row = await db.AfterSales.SingleAsync(x => x.AfterSaleId == afterSaleId);
        row.Status.Should().Be("completed");
        row.FinanceVoucherNo.Should().Be("V-OMS-REFUND-STUB");

        var sync = await _client.PostAsync($"/api/after-sale/{afterSaleId}/sync-finance", null);
        var syncDoc = await sync.Content.ReadFromJsonAsync<JsonDocument>(Json);
        syncDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        syncDoc.RootElement.GetProperty("data").GetProperty("financeVoucherNo").GetString()
            .Should().Be("V-OMS-REFUND-STUB");
    }
}
