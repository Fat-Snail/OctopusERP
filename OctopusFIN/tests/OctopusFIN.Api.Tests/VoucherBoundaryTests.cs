using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusFIN.Api.Tests;

/// <summary>FR-15：复式记账高风险边界补强（借贷方向、科目、作废、关账、筛选）。</summary>
public class VoucherBoundaryTests : IClassFixture<FinTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public VoucherBoundaryTests(FinTestFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task<JsonDocument> PostVoucherAsync(object body)
    {
        var resp = await _client.PostAsJsonAsync("/api/voucher", body);
        return (await resp.Content.ReadFromJsonAsync<JsonDocument>(_json))!;
    }

    private static object Entry(long accountId, decimal debit, decimal credit) =>
        new { accountId, summary = "边界测试", debitAmount = debit, creditAmount = credit, currency = "CNY" };

    [Fact]
    public async Task CreateVoucher_BothDebitAndCreditOnOneLine_Returns400()
    {
        var doc = await PostVoucherAsync(new
        {
            summary = "同分录借贷双向",
            entries = new[] { Entry(2L, 100m, 100m), Entry(11L, 0m, 0m) }
        });
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        doc.RootElement.GetProperty("msg").GetString().Should().Contain("不能同时");
    }

    [Fact]
    public async Task CreateVoucher_NegativeAmount_Returns400()
    {
        var doc = await PostVoucherAsync(new
        {
            summary = "负金额",
            entries = new[] { Entry(2L, -100m, 0m), Entry(11L, 0m, -100m) }
        });
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        doc.RootElement.GetProperty("msg").GetString().Should().Contain("≥ 0");
    }

    [Fact]
    public async Task CreateVoucher_AllZero_Returns400()
    {
        var doc = await PostVoucherAsync(new
        {
            summary = "全零金额",
            entries = new[] { Entry(2L, 0m, 0m), Entry(11L, 0m, 0m) }
        });
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        doc.RootElement.GetProperty("msg").GetString().Should().Contain("不能同时为 0");
    }

    [Fact]
    public async Task CreateVoucher_UnknownAccount_Returns400()
    {
        var doc = await PostVoucherAsync(new
        {
            summary = "不存在科目",
            entries = new[] { Entry(9999L, 100m, 0m), Entry(11L, 0m, 100m) }
        });
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        doc.RootElement.GetProperty("msg").GetString().Should().Contain("不存在");
    }

    [Fact]
    public async Task VoidVoucher_DraftThenCannotPost()
    {
        var created = await PostVoucherAsync(new
        {
            summary = "作废后再过账",
            entries = new[] { Entry(2L, 200m, 0m), Entry(11L, 0m, 200m) }
        });
        var id = created.RootElement.GetProperty("data").GetProperty("voucherId").GetInt64();

        var voidResp = await _client.PutAsync($"/api/voucher/{id}/void", null);
        var voidDoc = await voidResp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        voidDoc!.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("void");

        var postResp = await _client.PutAsync($"/api/voucher/{id}/post", null);
        var postDoc = await postResp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        postDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
    }

    [Fact]
    public async Task VoidVoucher_AlreadyPosted_Returns400()
    {
        var created = await PostVoucherAsync(new
        {
            summary = "已过账作废拦截",
            entries = new[] { Entry(2L, 300m, 0m), Entry(11L, 0m, 300m) }
        });
        var id = created.RootElement.GetProperty("data").GetProperty("voucherId").GetInt64();
        await _client.PutAsync($"/api/voucher/{id}/post", null);

        var voidResp = await _client.PutAsync($"/api/voucher/{id}/void", null);
        var voidDoc = await voidResp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        voidDoc!.RootElement.GetProperty("code").GetInt32().Should().Be(400);
        voidDoc.RootElement.GetProperty("msg").GetString().Should().Contain("红字冲销");
    }

    [Fact]
    public async Task PostVoucher_InClosedPeriod_Returns400()
    {
        var created = await PostVoucherAsync(new
        {
            periodId = 1L, // 种子里 periodId=1 为 closed
            summary = "关账期过账拦截",
            entries = new[] { Entry(2L, 400m, 0m), Entry(11L, 0m, 400m) }
        });
        // 关账期禁止录入，先确认录入已被拦截（不会创建过账凭证）
        created.RootElement.GetProperty("code").GetInt32().Should().Be(400);
    }

    [Fact]
    public async Task GetVoucherList_FiltersByStatusAndSource()
    {
        var created = await PostVoucherAsync(new
        {
            summary = "筛选测试",
            source = "boundary-source",
            entries = new[] { Entry(2L, 500m, 0m), Entry(11L, 0m, 500m) }
        });
        created.RootElement.GetProperty("code").GetInt32().Should().Be(200);

        var resp = await _client.GetAsync("/api/voucher?status=draft&source=boundary-source&pageNum=1&pageSize=5");
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(_json);
        doc!.RootElement.GetProperty("data").GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(1);
        foreach (var row in doc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray())
        {
            row.GetProperty("status").GetString().Should().Be("draft");
            row.GetProperty("source").GetString().Should().Be("boundary-source");
        }
    }

    [Fact]
    public async Task CreateVoucher_MultiLine_PreservesDebitCreditTotals()
    {
        var doc = await PostVoucherAsync(new
        {
            summary = "多分录分摊",
            entries = new[]
            {
                Entry(2L, 600m, 0m),
                Entry(13L, 400m, 0m),
                Entry(11L, 0m, 1000m),
            }
        });
        var data = doc.RootElement.GetProperty("data");
        data.GetProperty("totalDebit").GetDecimal().Should().Be(1000m);
        data.GetProperty("totalCredit").GetDecimal().Should().Be(1000m);
        var entries = data.GetProperty("entries").EnumerateArray().ToList();
        entries.Should().HaveCount(3);
        entries.Select(e => e.GetProperty("lineOrder").GetInt32()).Should().Equal(1, 2, 3);
    }
}
