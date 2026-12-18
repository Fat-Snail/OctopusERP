using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace OctopusCRM.Api.Tests;

/// <summary>
/// CRM 客户治理（YE-25/YE-26）回归：归属范围、字段脱敏、查重不泄密、
/// 公海领取/退回、联系方式留痕、跟进留痕与管理员审计。
/// </summary>
public class CustomerGovernanceTests : IClassFixture<CrmTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CustomerGovernanceTests(CrmTestFactory factory) =>
        _client = factory.CreateClient();

    private static HttpRequestMessage Req(HttpMethod method, string url, long userId = 1,
        string role = "admin", object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Add("X-Test-UserId", userId.ToString());
        req.Headers.Add("X-Test-Role", role);
        if (body != null) req.Content = JsonContent.Create(body);
        return req;
    }

    private async Task<JsonDocument> SendAsync(HttpMethod method, string url, long userId = 1,
        string role = "admin", object? body = null)
    {
        var resp = await _client.SendAsync(Req(method, url, userId, role, body));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!;
    }

    private async Task<long> FindCustomerIdAsync(string keyword)
    {
        var doc = await SendAsync(HttpMethod.Get, $"/api/customer?keyword={Uri.EscapeDataString(keyword)}");
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows");
        rows.GetArrayLength().Should().BeGreaterThan(0, $"应能查到 {keyword}");
        return rows[0].GetProperty("customerId").GetInt64();
    }

    [Fact]
    public async Task LiSiCustomers_ArePrivateOwnedWithLifecycleAndPrivacy()
    {
        var doc = await SendAsync(HttpMethod.Get, "/api/customer?keyword=CUS-LS-");
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().HaveCountGreaterThanOrEqualTo(3);
        foreach (var row in rows)
        {
            row.GetProperty("ownerUserId").GetInt64().Should().Be(3);
            row.GetProperty("ownershipType").GetString().Should().Be("private");
            row.GetProperty("privacyLevel").GetString().Should().Be("restricted");
            var stage = row.GetProperty("lifecycleStage").GetString();
            stage.Should().BeOneOf("won", "qualified");
            row.GetProperty("isMine").GetBoolean().Should().BeFalse("admin 视角非本人");
        }
    }

    [Fact]
    public async Task OtherSales_CannotSeeOrEditLiSiPrivateCustomer()
    {
        var id = await FindCustomerIdAsync("淘乐乐淘宝店铺");

        var detail = await SendAsync(HttpMethod.Get, $"/api/customer/{id}", userId: 2, role: "common");
        detail.RootElement.GetProperty("code").GetInt32().Should().Be(404);

        var update = await SendAsync(HttpMethod.Put, $"/api/customer/{id}", userId: 2, role: "editor",
            body: new { customerName = "被篡改" });
        update.RootElement.GetProperty("code").GetInt32().Should().Be(404);

        var list = await SendAsync(HttpMethod.Get, "/api/customer", userId: 2, role: "common");
        list.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray()
            .Any(r => r.GetProperty("customerId").GetInt64() == id).Should().BeFalse();
    }

    [Fact]
    public async Task Contacts_AreMaskedByDefault_AndRevealIsAudited()
    {
        var id = await FindCustomerIdAsync("淘乐乐淘宝店铺");
        var detail = await SendAsync(HttpMethod.Get, $"/api/customer/{id}", userId: 3, role: "yiyi_sales");
        var data = detail.RootElement.GetProperty("data");
        data.GetProperty("isMasked").GetBoolean().Should().BeTrue("业务员默认也是脱敏视图");
        var contacts = data.GetProperty("contacts").EnumerateArray().ToList();
        contacts.Should().NotBeEmpty();
        var maskedPhone = contacts[0].GetProperty("phone").GetString()!;
        maskedPhone.Should().Contain("****");
        contacts[0].GetProperty("isMasked").GetBoolean().Should().BeTrue();

        var noReason = await SendAsync(HttpMethod.Post,
            $"/api/customer/{id}/contact/{contacts[0].GetProperty("contactId").GetInt64()}/reveal",
            userId: 3, role: "editor", body: new { reason = "" });
        noReason.RootElement.GetProperty("code").GetInt32().Should().Be(404);

        var revealed = await SendAsync(HttpMethod.Post,
            $"/api/customer/{id}/contact/{contacts[0].GetProperty("contactId").GetInt64()}/reveal",
            userId: 3, role: "editor", body: new { reason = "电话沟通下月补货计划" });
        revealed.RootElement.GetProperty("data").GetProperty("phone").GetString().Should().Be("13008409432");

        var logs = await SendAsync(HttpMethod.Get, $"/api/customer/{id}/access-logs");
        logs.RootElement.GetProperty("data").EnumerateArray()
            .Any(l => l.GetProperty("action").GetString() == "reveal_contact" &&
                      l.GetProperty("reason").GetString() == "电话沟通下月补货计划").Should().BeTrue();
    }

    [Fact]
    public async Task DuplicateCheck_ShowsOwnerHintWithoutContactDetails()
    {
        var doc = await SendAsync(HttpMethod.Get,
            "/api/customer/duplicate-check?name=" + Uri.EscapeDataString("淘乐乐"));
        var hints = doc.RootElement.GetProperty("data").EnumerateArray().ToList();
        hints.Should().NotBeEmpty();
        hints[0].GetProperty("message").GetString().Should().Contain("跟进中");
        var json = JsonSerializer.Serialize(hints);
        json.Should().NotContain("13008409432", "查重结果不能泄露手机号");
        json.Should().NotContain("address", "查重结果不能泄露地址字段");
        hints[0].GetProperty("state").GetString().Should().BeOneOf("mine", "occupied", "pool");
    }

    [Fact]
    public async Task ClaimPoolCustomer_SetsOwnerAndBlocksDuplicateClaim()
    {
        var list = await SendAsync(HttpMethod.Get, "/api/customer?scope=pool&stage=pool");
        var rows = list.RootElement.GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty("演示数据应包含公海客户");
        // 管理员视图 canClaim=false（领取是业务员动作），以无负责人判定公海客户
        var target = rows.First(r => r.GetProperty("ownerUserId").ValueKind == JsonValueKind.Null);
        var id = target.GetProperty("customerId").GetInt64();

        var claimed = await SendAsync(HttpMethod.Post, $"/api/customer/{id}/claim", userId: 2, role: "editor");
        claimed.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        claimed.RootElement.GetProperty("data").GetProperty("ownerUserId").GetInt64().Should().Be(2);
        claimed.RootElement.GetProperty("data").GetProperty("protectionUntil").GetString().Should().NotBeNullOrEmpty();

        var second = await SendAsync(HttpMethod.Post, $"/api/customer/{id}/claim", userId: 3, role: "editor");
        second.RootElement.GetProperty("code").GetInt32().Should().Be(404, "已被领取的客户不能再领取");

        var otherView = await SendAsync(HttpMethod.Get, $"/api/customer/{id}", userId: 3, role: "common");
        otherView.RootElement.GetProperty("code").GetInt32().Should().Be(404);

        var released = await SendAsync(HttpMethod.Post, $"/api/customer/{id}/release", userId: 2, role: "editor");
        released.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var poolAgain = await SendAsync(HttpMethod.Get, $"/api/customer/{id}", userId: 3, role: "common");
        poolAgain.RootElement.GetProperty("code").GetInt32().Should().Be(200, "退回公海后重新可见");
    }

    [Fact]
    public async Task FollowUp_IsLoggedAndUpdatesEffectiveFollowUpTime()
    {
        var id = await FindCustomerIdAsync("福州天成超市");
        var created = await SendAsync(HttpMethod.Post, $"/api/customer/{id}/follow-ups", userId: 3, role: "editor",
            body: new
            {
                channel = "wechat",
                content = "企微确认下月童趣系列订货量",
                nextAction = "23日前再次询问缺货",
                contactedAt = DateTime.UtcNow,
            });
        created.RootElement.GetProperty("code").GetInt32().Should().Be(200);

        var rows = await SendAsync(HttpMethod.Get, $"/api/customer/{id}/follow-ups", userId: 3, role: "yiyi_sales");
        rows.RootElement.GetProperty("data").EnumerateArray()
            .Any(f => f.GetProperty("content").GetString() == "企微确认下月童趣系列订货量").Should().BeTrue();

        var detail = await SendAsync(HttpMethod.Get, $"/api/customer/{id}", userId: 3, role: "yiyi_sales");
        detail.RootElement.GetProperty("data").GetProperty("lastFollowUpAt").GetString().Should().NotBeNull();

        var logs = await SendAsync(HttpMethod.Get, $"/api/customer/{id}/access-logs");
        logs.RootElement.GetProperty("data").EnumerateArray()
            .Any(l => l.GetProperty("action").GetString() == "follow_up").Should().BeTrue();
    }

    [Fact]
    public async Task AccessLogs_AreAdminOnly()
    {
        var id = await FindCustomerIdAsync("天使美贸易公司");
        var doc = await SendAsync(HttpMethod.Get, $"/api/customer/{id}/access-logs", userId: 2, role: "common");
        doc.RootElement.GetProperty("code").GetInt32().Should().Be(404);
    }

    [Fact]
    public async Task FollowUpLog_IsGroupOnlyAndShowsSalesFollowUps()
    {
        var id = await FindCustomerIdAsync("福州天成超市");
        var content = $"集团日志可见性测试-{Guid.NewGuid():N}";
        var added = await SendAsync(HttpMethod.Post, $"/api/customer/{id}/follow-ups", userId: 3, role: "editor",
            body: new { channel = "wechat", content });
        added.RootElement.GetProperty("code").GetInt32().Should().Be(200);

        var log = await SendAsync(HttpMethod.Get, $"/api/customer/follow-up-log?keyword={Uri.EscapeDataString(content)}");
        log.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        var rows = log.RootElement.GetProperty("data").EnumerateArray().ToList();
        rows.Should().ContainSingle();
        rows[0].GetProperty("customerId").GetInt64().Should().Be(id);
        rows[0].GetProperty("source").GetString().Should().Be("manual");
        rows[0].GetProperty("createdByName").GetString().Should().Be("lisi");
        rows[0].GetProperty("ownerUserId").GetInt64().Should().Be(3);

        var denied = await SendAsync(HttpMethod.Get, "/api/customer/follow-up-log", userId: 3, role: "yiyi_sales");
        denied.RootElement.GetProperty("code").GetInt32().Should().Be(404);
    }

    [Fact]
    public async Task ReminderDone_WritesGroupVisibleLogOnlyOncePerMonth()
    {
        var list = await SendAsync(HttpMethod.Get, "/api/follow-up-reminder?assignedTo=3", userId: 3, role: "yiyi_sales");
        var reminders = list.RootElement.GetProperty("data").EnumerateArray().ToList();
        reminders.Should().NotBeEmpty();
        var target = reminders[0].GetProperty("reminder");

        for (var i = 0; i < 2; i++)
        {
            var done = await SendAsync(HttpMethod.Put,
                $"/api/follow-up-reminder/{target.GetProperty("reminderId").GetInt64()}/done",
                userId: 3, role: "editor", body: new { month = "2099-01" });
            done.RootElement.GetProperty("code").GetInt32().Should().Be(200);
        }

        var action = target.GetProperty("action").GetString()!;
        var log = await SendAsync(HttpMethod.Get,
            $"/api/customer/follow-up-log?keyword={Uri.EscapeDataString(action)}");
        var customerId = target.GetProperty("customerId").GetInt64();
        var rows = log.RootElement.GetProperty("data").EnumerateArray()
            .Where(r => r.GetProperty("customerId").GetInt64() == customerId).ToList();
        var reminderRows = rows.Where(r => r.GetProperty("source").GetString() == "reminder").ToList();
        reminderRows.Should().ContainSingle("同一提醒同月重复点完成不应重复留痕");
        reminderRows[0].GetProperty("createdByName").GetString().Should().Be("lisi");
        reminderRows[0].GetProperty("content").GetString().Should().Contain(action);
    }
}
