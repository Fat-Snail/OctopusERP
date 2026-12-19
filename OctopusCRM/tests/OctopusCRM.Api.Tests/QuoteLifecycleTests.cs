using FluentAssertions;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusCRM.Api.Tests;

/// <summary>
/// 报价管理 P0~P3 回归：生命周期、版本、取价、预检、定价锁定与规则种子。
/// </summary>
public class QuoteLifecycleTests : IClassFixture<CrmTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public QuoteLifecycleTests(CrmTestFactory factory) => _client = factory.CreateClient();

    private static HttpRequestMessage Req(HttpMethod method, string url, long userId = 1,
        string role = "editor", object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("X-Test-UserId", userId.ToString());
        req.Headers.Add("X-Test-Role", role);
        if (body != null) req.Content = JsonContent.Create(body);
        return req;
    }

    private async Task<(HttpStatusCode Status, JsonDocument Doc)> SendAsync(
        HttpMethod method, string url, long userId = 1, string role = "editor", object? body = null)
    {
        var resp = await _client.SendAsync(Req(method, url, userId, role, body));
        var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(Json);
        return (resp.StatusCode, doc!);
    }

    private async Task<long> CreateQuoteAsync(string title)
    {
        var customers = await SendAsync(HttpMethod.Get, "/api/customer?keyword=示例客户1");
        var customerId = customers.Doc.RootElement.GetProperty("data").GetProperty("rows")[0]
            .GetProperty("customerId").GetInt64();
        var inq = await SendAsync(HttpMethod.Post, "/api/inquiry", body: new { customerId, title, assignedTo = 2 });
        var inqId = inq.Doc.RootElement.GetProperty("data").GetProperty("inquiryId").GetInt64();
        var q = await SendAsync(HttpMethod.Post, "/api/quote", body: new { inquiryId = inqId, customerId, currency = "CNY" });
        return q.Doc.RootElement.GetProperty("data").GetProperty("quoteId").GetInt64();
    }

    [Fact]
    public async Task PricingRules_AreSeeded()
    {
        var lists = await SendAsync(HttpMethod.Get, "/api/pricing/price-lists");
        lists.Doc.RootElement.GetProperty("data").GetArrayLength().Should().BeGreaterThanOrEqualTo(2);
        var policies = await SendAsync(HttpMethod.Get, "/api/pricing/discount-policies");
        policies.Doc.RootElement.GetProperty("data").GetArrayLength().Should().BeGreaterThanOrEqualTo(3);
        var rules = await SendAsync(HttpMethod.Get, "/api/pricing/approval-rules");
        rules.Doc.RootElement.GetProperty("data").GetArrayLength().Should().BeGreaterThanOrEqualTo(4);
    }

    [Fact]
    public async Task NewQuote_HasVersionRootAndStatusLog()
    {
        var id = await CreateQuoteAsync("生命周期测试询盘");
        var detail = await SendAsync(HttpMethod.Get, $"/api/quote/{id}");
        var data = detail.Doc.RootElement.GetProperty("data");
        data.GetProperty("status").GetString().Should().Be("draft");
        data.GetProperty("revisionNo").GetInt32().Should().Be(1);
        data.GetProperty("rootQuoteId").GetInt64().Should().Be(id);
        data.GetProperty("approvalStatus").GetString().Should().Be("none");

        var logs = await SendAsync(HttpMethod.Get, $"/api/quote/{id}/status-log");
        logs.Doc.RootElement.GetProperty("data").EnumerateArray()
            .Should().Contain(x => x.GetProperty("action").GetString() == "create");
    }

    [Fact]
    public async Task Activate_WithoutItems_IsBlocked()
    {
        var id = await CreateQuoteAsync("空明细激活测试");
        var pre = await SendAsync(HttpMethod.Get, $"/api/quote/{id}/precheck");
        pre.Doc.RootElement.GetProperty("data").GetProperty("canSubmit").GetBoolean().Should().BeFalse();
        pre.Doc.RootElement.GetProperty("data").GetProperty("blockers").EnumerateArray()
            .Any(x => x.GetString()!.Contains("明细为空")).Should().BeTrue();

        var act = await SendAsync(HttpMethod.Post, $"/api/quote/{id}/activate");
        act.Doc.RootElement.GetProperty("code").GetInt32().Should().Be(400);
    }

    [Fact]
    public async Task Activate_WithItem_AutoPassesAndReviseCreatesNewVersion()
    {
        var id = await CreateQuoteAsync("激活修订测试");
        var add = await SendAsync(HttpMethod.Post, $"/api/quote/{id}/item", body: new
        {
            productName = "测试商品", quantity = 2m, unitPrice = 50m,
        });
        add.Doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);

        var act = await SendAsync(HttpMethod.Post, $"/api/quote/{id}/activate");
        act.Doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var detail = await SendAsync(HttpMethod.Get, $"/api/quote/{id}");
        detail.Doc.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("active");
        detail.Doc.RootElement.GetProperty("data").GetProperty("approvalStatus").GetString().Should().Be("auto_passed");

        // 低价明细（50元 × 2 = 100）不触发 5 万金额规则，自动通过
        var revise = await SendAsync(HttpMethod.Post, $"/api/quote/{id}/revise");
        revise.Doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var newId = revise.Doc.RootElement.GetProperty("data").GetProperty("quoteId").GetInt64();
        newId.Should().NotBe(id);
        var newDetail = await SendAsync(HttpMethod.Get, $"/api/quote/{newId}");
        newDetail.Doc.RootElement.GetProperty("data").GetProperty("revisionNo").GetInt32().Should().Be(2);
        newDetail.Doc.RootElement.GetProperty("data").GetProperty("rootQuoteId").GetInt64().Should().Be(id);
        newDetail.Doc.RootElement.GetProperty("data").GetProperty("items").GetArrayLength().Should().Be(1);

        var oldDetail = await SendAsync(HttpMethod.Get, $"/api/quote/{id}");
        oldDetail.Doc.RootElement.GetProperty("data").GetProperty("status").GetString().Should().Be("superseded");

        var versions = await SendAsync(HttpMethod.Get, $"/api/quote/{newId}/versions");
        versions.Doc.RootElement.GetProperty("data").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public async Task Close_IsTerminalAndBlocksRevise()
    {
        var id = await CreateQuoteAsync("关闭终态测试");
        await SendAsync(HttpMethod.Post, $"/api/quote/{id}/item", body: new
        {
            productName = "测试商品", quantity = 1m, unitPrice = 100m,
        });
        await SendAsync(HttpMethod.Post, $"/api/quote/{id}/activate");
        var close = await SendAsync(HttpMethod.Post, $"/api/quote/{id}/close", body: new { reason = "rejected" });
        close.Doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var revise = await SendAsync(HttpMethod.Post, $"/api/quote/{id}/revise");
        revise.Doc.RootElement.GetProperty("code").GetInt32().Should().Be(400);
    }

    [Fact]
    public async Task ApplyPrice_FillsSnapshotFields()
    {
        var id = await CreateQuoteAsync("取价测试");
        await SendAsync(HttpMethod.Post, $"/api/quote/{id}/item", body: new
        {
            productName = "标准商品", quantity = 3m, unitPrice = 60m,
        });
        var price = await SendAsync(HttpMethod.Post, $"/api/quote/{id}/price", body: new { });
        price.Doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var detail = await SendAsync(HttpMethod.Get, $"/api/quote/{id}");
        var item = detail.Doc.RootElement.GetProperty("data").GetProperty("items")[0];
        item.GetProperty("listPrice").GetDecimal().Should().BeGreaterThan(0);
        item.GetProperty("amount").GetDecimal().Should().Be(item.GetProperty("quantity").GetDecimal() * item.GetProperty("unitPrice").GetDecimal());
    }

    [Fact]
    public async Task DiscountOverPolicy_RequiresApproval()
    {
        var id = await CreateQuoteAsync("折扣超限测试");
        // 标准价 100，报价 50 → 折扣 50%，超 editor 10% 权限
        await SendAsync(HttpMethod.Post, $"/api/quote/{id}/item", body: new
        {
            productName = "折扣商品", quantity = 1m, unitPrice = 100m,
        });
        var detail = await SendAsync(HttpMethod.Get, $"/api/quote/{id}");
        var itemId = detail.Doc.RootElement.GetProperty("data").GetProperty("items")[0].GetProperty("itemId").GetInt64();
        await SendAsync(HttpMethod.Put, $"/api/quote/item/{itemId}", body: new { unitPrice = 50m });

        var pre = await SendAsync(HttpMethod.Get, $"/api/quote/{id}/precheck");
        pre.Doc.RootElement.GetProperty("data").GetProperty("requiresApproval").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task QuoteList_KeywordSearchWorks()
    {
        var id = await CreateQuoteAsync("关键字搜索测试询盘");
        var detail = await SendAsync(HttpMethod.Get, $"/api/quote/{id}");
        var code = detail.Doc.RootElement.GetProperty("data").GetProperty("quoteCode").GetString()!;
        var list = await SendAsync(HttpMethod.Get, "/api/quote?keyword=" + Uri.EscapeDataString(code));
        list.Doc.RootElement.GetProperty("data").GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(1);
        var all = await SendAsync(HttpMethod.Get, "/api/quote");
        all.Doc.RootElement.GetProperty("data").GetProperty("rows")[0]
            .TryGetProperty("inquiryCode", out _).Should().BeTrue();
    }

    [Fact]
    public async Task ContractFromQuote_PriceLocked_AndUnlockNeedsReason()
    {
        var id = await CreateQuoteAsync("合同锁价测试");
        await SendAsync(HttpMethod.Post, $"/api/quote/{id}/item", body: new
        {
            productName = "锁价商品", quantity = 2m, unitPrice = 100m,
        });
        await SendAsync(HttpMethod.Post, $"/api/quote/{id}/activate");
        await SendAsync(HttpMethod.Post, $"/api/quote/{id}/close", body: new { reason = "accepted" });

        var con = await SendAsync(HttpMethod.Post, "/api/contract", body: new
        {
            quoteId = id, title = "锁价测试合同",
        });
        con.Doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var contractId = con.Doc.RootElement.GetProperty("data").GetProperty("contractId").GetInt64();
        var detail = await SendAsync(HttpMethod.Get, $"/api/contract/{contractId}");
        var itemId = detail.Doc.RootElement.GetProperty("data").GetProperty("items")[0].GetProperty("itemId").GetInt64();
        detail.Doc.RootElement.GetProperty("data").GetProperty("items")[0]
            .GetProperty("priceLocked").GetBoolean().Should().BeTrue();

        // 无理由改价被拒
        var denied = await SendAsync(HttpMethod.Put, $"/api/contract/{contractId}/items/{itemId}/price",
            body: new { unitPrice = 50m });
        denied.Doc.RootElement.GetProperty("code").GetInt32().Should().Be(400);

        // 带理由解锁成功 + 留痕
        var ok = await SendAsync(HttpMethod.Put, $"/api/contract/{contractId}/items/{itemId}/price",
            body: new { unitPrice = 50m, reason = "客户重新议价" });
        ok.Doc.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var logs = await SendAsync(HttpMethod.Get, $"/api/contract/{contractId}/unlock-logs");
        logs.Doc.RootElement.GetProperty("data").GetArrayLength().Should().Be(1);
    }
}
