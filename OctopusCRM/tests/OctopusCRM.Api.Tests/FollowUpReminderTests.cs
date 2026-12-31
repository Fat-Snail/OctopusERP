using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OctopusCommon.Seeding;
using OctopusCRM.Api.Persistence;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Tests;

/// <summary>
/// 周期性跟进提醒补齐：到期/逾期计算、CRUD、服务端数据范围（业务员仅本人，admin 全量）。
/// 服务层用独立内存库 + 模拟身份精确控制；HTTP 层验证端点 scope 强制与越权 404。
/// </summary>
public class FollowUpReminderTests : IClassFixture<CrmTestFactory>
{
    private readonly HttpClient _client;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public FollowUpReminderTests(CrmTestFactory factory) => _client = factory.CreateClient();

    private static HttpRequestMessage Req(HttpMethod m, string url, string? role = null,
        string? userId = null, object? body = null)
    {
        var req = new HttpRequestMessage(m, url);
        if (userId is not null) req.Headers.Add("X-Test-UserId", userId);
        if (role is not null) req.Headers.Add("X-Test-Role", role);
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    private static SqliteConnection NewDb(out CrmDbContext db)
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(conn).Options;
        db = new CrmDbContext(options);
        db.Database.EnsureCreated();
        return conn;
    }

    /// <summary>从 API 动态取一个真实客户 ID，避免硬编码与种子顺序耦合。</summary>
    private async Task<long> AnyCustomerId()
    {
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/customer?size=1", role: "admin", userId: "1"));
        var root = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!.RootElement;
        return root.GetProperty("data").GetProperty("rows")[0].GetProperty("customerId").GetInt64();
    }

    // 用实例字段存 HttpContext，避免 HttpContextAccessor 的静态 AsyncLocal 在多实例间串扰
    private sealed class FakeAccessor(HttpContext ctx) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = ctx;
    }

    private static FollowUpReminderService Svc(CrmDbContext db, string userId, params string[] roles)
    {
        var claims = new List<Claim> { new("sub", userId) };
        claims.AddRange(roles.Select(r => new Claim("role", r)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
        var accessor = new FakeAccessor(new DefaultHttpContext { User = principal });
        return new FollowUpReminderService(db, accessor);
    }

    // ── 种子：其他客户提醒 ──────────────────────────────

    [Fact]
    public void SeedAdditionalReminders_IsIdempotent_AndOwnedByLiSi()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.Seed(db);
        CrmDbSeeder.SeedAdditionalReminders(db); // 再跑一次

        foreach (var (code, customerCode, day, action, owner) in DemoCompanyProfile.AdditionalReminders)
        {
            var r = db.FollowUpReminders.SingleOrDefault(x => x.ReminderCode == code);
            r.Should().NotBeNull();
            r!.DayOfMonth.Should().Be(day);
            r.Action.Should().Be(action);
            r.AssignedTo.Should().Be(owner);
            var customer = db.Customers.Single(c => c.CustomerCode == customerCode);
            r.CustomerId.Should().Be(customer.CustomerId);
        }
        db.FollowUpReminders.Count(x => x.ReminderCode.StartsWith("RM-EY-"))
            .Should().Be(DemoCompanyProfile.AdditionalReminders.Length);
    }

    // ── 数据范围 ────────────────────────────────────────

    [Fact]
    public async Task Scope_ResolveOwner_AdminCanSpecify_SalesForcedToSelf()
    {
        using var conn = NewDb(out var db);
        var admin = Svc(db, "1", "admin");
        var sales = Svc(db, "3", "yiyi_sales");

        admin.ResolveScopeOwner(null).Should().BeNull();      // admin 全量
        admin.ResolveScopeOwner(99).Should().Be(99);          // admin 可指定
        sales.ResolveScopeOwner(99).Should().Be(3);           // 业务员强制本人，忽略传参
        sales.ResolveScopeOwner(null).Should().Be(3);
    }

    [Fact]
    public async Task GetList_SalesSeesOnlySelf_AdminSeesAll()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.Seed(db);

        var sales = Svc(db, "3", "yiyi_sales");
        var salesRows = await sales.GetListAsync(assignedTo: 1, status: null); // 试图越权看 admin
        salesRows.Should().NotBeEmpty();
        salesRows.Should().OnlyContain(v => v.Reminder.AssignedTo == 3);

        var admin = Svc(db, "1", "admin");
        var allRows = await admin.GetListAsync(null, null);
        allRows.Count.Should().Be(db.FollowUpReminders.Count());
    }

    // ── 到期计算 ────────────────────────────────────────

    [Fact]
    public async Task DueState_Computed_ByDayAndLastDoneMonth()
    {
        using var conn = NewDb(out var db);
        CrmDbSeeder.Seed(db);
        var customerId = db.Customers.First().CustomerId;
        var today = DateTime.Today;
        var month = today.ToString("yyyy-MM");
        var pastDay = Math.Max(1, today.Day - 1);
        // 月末最后一天没有「本月更晚的日子」，futureDay 会被夹到当天（due_today），断言需按实际日历判断
        var daysInMonth = DateTime.DaysInMonth(today.Year, today.Month);
        var futureDay = Math.Min(daysInMonth, today.Day + 1);
        var expectFutureState = today.Day < daysInMonth ? "upcoming" : "due_today";

        db.FollowUpReminders.AddRange(
            new CrmFollowUpReminder { ReminderCode = "T-OVERDUE", CustomerId = customerId, DayOfMonth = pastDay, Action = "逾期", AssignedTo = 3, Status = "active", CreatedAt = today, UpdatedAt = today },
            new CrmFollowUpReminder { ReminderCode = "T-DONE", CustomerId = customerId, DayOfMonth = pastDay, Action = "已完成", AssignedTo = 3, Status = "active", LastDoneMonth = month, CreatedAt = today, UpdatedAt = today },
            new CrmFollowUpReminder { ReminderCode = "T-PAUSED", CustomerId = customerId, DayOfMonth = pastDay, Action = "暂停", AssignedTo = 3, Status = "paused", CreatedAt = today, UpdatedAt = today },
            new CrmFollowUpReminder { ReminderCode = "T-FUTURE", CustomerId = customerId, DayOfMonth = futureDay, Action = "未到期", AssignedTo = 3, Status = "active", CreatedAt = today, UpdatedAt = today }
        );
        db.SaveChanges();

        var svc = Svc(db, "3", "yiyi_sales");
        var rows = await svc.GetListAsync(null, null);
        rows.Single(v => v.Reminder.ReminderCode == "T-OVERDUE").DueState.Should().Be("overdue");
        rows.Single(v => v.Reminder.ReminderCode == "T-DONE").DueState.Should().Be("done");
        rows.Single(v => v.Reminder.ReminderCode == "T-PAUSED").DueState.Should().Be("paused");
        rows.Single(v => v.Reminder.ReminderCode == "T-FUTURE").DueState.Should().Be(expectFutureState);

        var due = await svc.GetDueAsync(); // 待办排除 done/paused
        due.Should().Contain(v => v.Reminder.ReminderCode == "T-OVERDUE");
        due.Should().NotContain(v => v.Reminder.ReminderCode == "T-DONE");
        due.Should().NotContain(v => v.Reminder.ReminderCode == "T-PAUSED");
    }

    // ── HTTP 端点：CRUD 与越权 ──────────────────────────

    [Fact]
    public async Task Http_SalesList_CannotSeeOtherOwner_EvenWithAssignedToParam()
    {
        var cid = await AnyCustomerId();
        // admin 建一条归属 userId=2 的提醒
        var created = await _client.SendAsync(Req(HttpMethod.Post, "/api/follow-up-reminder",
            role: "admin", userId: "1", new { customerId = cid, dayOfMonth = 5, action = "他人提醒", assignedTo = 2 }));
        var body = await created.Content.ReadFromJsonAsync<JsonDocument>(Json);
        body!.RootElement.GetProperty("code").GetInt32().Should().Be(200);

        // 李四即使传 assignedTo=2 也只能看本人
        var resp = await _client.SendAsync(Req(HttpMethod.Get, "/api/follow-up-reminder?assignedTo=2",
            role: "yiyi_sales", userId: "3"));
        var rows = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!
            .RootElement.GetProperty("data").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(r => r.GetProperty("reminder").GetProperty("assignedTo").GetInt64() == 3);
    }

    [Fact]
    public async Task Http_Sales_Create_OwnerForcedToSelf()
    {
        var cid = await AnyCustomerId();
        var resp = await _client.SendAsync(Req(HttpMethod.Post, "/api/follow-up-reminder",
            role: "editor", userId: "3",
            new { customerId = cid, dayOfMonth = 9, action = "我的新提醒", assignedTo = 99 }));
        var body = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!
            .RootElement;
        body.GetProperty("code").GetInt32().Should().Be(200);
        body.GetProperty("data").GetProperty("assignedTo").GetInt64().Should().Be(3);
    }

    [Fact]
    public async Task Http_Sales_UpdateOtherOwner_Is404()
    {
        var cid = await AnyCustomerId();
        // 找一条不属于李四的提醒（admin 建一条归属 2）
        var created = await _client.SendAsync(Req(HttpMethod.Post, "/api/follow-up-reminder",
            role: "admin", userId: "1", new { customerId = cid, dayOfMonth = 5, action = "越权目标", assignedTo = 2 }));
        var id = (await created.Content.ReadFromJsonAsync<JsonDocument>(Json))!
            .RootElement.GetProperty("data").GetProperty("reminderId").GetInt64();

        var resp = await _client.SendAsync(Req(HttpMethod.Put, $"/api/follow-up-reminder/{id}",
            role: "editor", userId: "3", new { dayOfMonth = 6, action = "篡改" }));
        var body = (await resp.Content.ReadFromJsonAsync<JsonDocument>(Json))!.RootElement;
        body.GetProperty("code").GetInt32().Should().Be(404);
    }
}
