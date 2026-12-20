using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusFIN.Api.Persistence;
using OctopusFIN.Api.Services;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

public class BudgetTests : IClassFixture<FinTestFactory>
{
    private readonly HttpClient _client;
    private readonly FinTestFactory _factory;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public BudgetTests(FinTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task Budget_ExecutionUsesPostedNonClosingVouchers_AndFlagsOverspend()
    {
        using var setup = _factory.Services.CreateScope();
        var db = setup.ServiceProvider.GetRequiredService<FinDbContext>();
        var period = await db.Periods.Where(x => x.Status == "open").OrderByDescending(x => x.PeriodId).FirstAsync();
        var bank = await db.Accounts.SingleAsync(x => x.AccountCode == "1002");
        var code = $"BUD-{Guid.NewGuid():N}"[..16];
        var expense = new FinAccount
        {
            AccountCode = code, AccountName = "预算测试费用", AccountType = "expense",
            Direction = "debit", Level = 1, IsLeaf = true, Status = "active", CreatedAt = DateTime.UtcNow,
        };
        db.Accounts.Add(expense);
        await db.SaveChangesAsync();

        var put = await _client.PutAsJsonAsync($"/api/budgets/{period.PeriodId}", new
        {
            items = new[] { new { accountCode = code, budgetAmount = 1000m } },
        });
        var putDoc = await put.Content.ReadFromJsonAsync<JsonDocument>(Json);
        putDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(200, putDoc.RootElement.ToString());
        putDoc.RootElement.GetProperty("data").GetProperty("rows")[0].GetProperty("actualAmount").GetDecimal().Should().Be(0m);

        using (var postScope = _factory.Services.CreateScope())
        {
            var postDb = postScope.ServiceProvider.GetRequiredService<FinDbContext>();
            var voucherSvc = postScope.ServiceProvider.GetRequiredService<VoucherService>();
            var date = new DateTime(period.Year, period.Month, 15, 0, 0, 0, DateTimeKind.Utc);
            var (v1, e1) = await voucherSvc.CreateAsync(new VoucherInput(period.PeriodId, date, "normal",
                "预算测试费用 1", "budget-test", $"BT1-{Guid.NewGuid():N}",
                new List<VoucherEntryInput>
                {
                    new(expense.AccountId, "测试费用", 300m, 0m, "CNY"),
                    new(bank.AccountId, "银行", 0m, 300m, "CNY"),
                }), 1);
            e1.Should().BeNull();
            (await voucherSvc.PostAsync(v1!.VoucherId)).voucher.Should().NotBeNull();
            var (v2, e2) = await voucherSvc.CreateAsync(new VoucherInput(period.PeriodId, date, "normal",
                "预算测试费用 2", "budget-test", $"BT2-{Guid.NewGuid():N}",
                new List<VoucherEntryInput>
                {
                    new(expense.AccountId, "测试费用", 800m, 0m, "CNY"),
                    new(bank.AccountId, "银行", 0m, 800m, "CNY"),
                }), 1);
            e2.Should().BeNull();
            var blocked = await voucherSvc.PostAsync(v2!.VoucherId);
            blocked.voucher.Should().BeNull();
            blocked.error.Should().Contain("超出预算");
        }

        var get = await _client.GetFromJsonAsync<JsonDocument>($"/api/budgets/{period.PeriodId}");
        var data = get!.RootElement.GetProperty("data");
        data.GetProperty("totalBudget").GetDecimal().Should().Be(1000m);
        data.GetProperty("totalActual").GetDecimal().Should().Be(300m, "被预算拦截的草稿不能计入实际");
        var row = data.GetProperty("rows")[0];
        row.GetProperty("accountCode").GetString().Should().Be(code);
        row.GetProperty("actualAmount").GetDecimal().Should().Be(300m);
        row.GetProperty("remainingAmount").GetDecimal().Should().Be(700m);
        row.GetProperty("usageRate").GetDecimal().Should().Be(30m);
        row.GetProperty("exceeded").GetBoolean().Should().BeFalse();

        var replace = await _client.PutAsJsonAsync($"/api/budgets/{period.PeriodId}", new
        {
            items = new[] { new { accountCode = code, budgetAmount = 2000m } },
        });
        var replaceDoc = await replace.Content.ReadFromJsonAsync<JsonDocument>(Json);
        replaceDoc!.RootElement.GetProperty("data").GetProperty("rows").GetArrayLength().Should().Be(1);
        replaceDoc.RootElement.GetProperty("data").GetProperty("rows")[0].GetProperty("remainingAmount").GetDecimal().Should().Be(1700m);
        using (var retryScope = _factory.Services.CreateScope())
        {
            var retryDb = retryScope.ServiceProvider.GetRequiredService<FinDbContext>();
            var voucherSvc = retryScope.ServiceProvider.GetRequiredService<VoucherService>();
            var draft = await retryDb.Vouchers.SingleAsync(x => x.Source == "budget-test" && x.Status == "draft");
            (await voucherSvc.PostAsync(draft.VoucherId)).voucher.Should().NotBeNull("预算调高后应可继续过账");
        }
        var after = await _client.GetFromJsonAsync<JsonDocument>($"/api/budgets/{period.PeriodId}");
        after!.RootElement.GetProperty("data").GetProperty("totalActual").GetDecimal().Should().Be(1100m);
        after.RootElement.GetProperty("data").GetProperty("rows")[0].GetProperty("remainingAmount").GetDecimal().Should().Be(900m);

        // 事后下调预算时，执行分析应能显示已发生的超支状态。
        await _client.PutAsJsonAsync($"/api/budgets/{period.PeriodId}",
            new { items = new[] { new { accountCode = code, budgetAmount = 1000m } } });
        var exceeded = await _client.GetFromJsonAsync<JsonDocument>($"/api/budgets/{period.PeriodId}");
        var exceededRow = exceeded!.RootElement.GetProperty("data").GetProperty("rows")[0];
        exceededRow.GetProperty("actualAmount").GetDecimal().Should().Be(1100m);
        exceededRow.GetProperty("remainingAmount").GetDecimal().Should().Be(-100m);
        exceededRow.GetProperty("usageRate").GetDecimal().Should().Be(110m);
        exceededRow.GetProperty("exceeded").GetBoolean().Should().BeTrue();
    }
}
