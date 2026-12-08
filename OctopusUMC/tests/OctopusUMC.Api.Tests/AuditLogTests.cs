using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;
using System.Net.Http.Json;
using System.Text.Json;

namespace OctopusUMC.Api.Tests;

/// <summary>UMC 审计流水：脱敏、追加写不可篡改、全量采集与只读查询。</summary>
public class AuditLogTests
{
    [Fact]
    public void MaskQuery_敏感参数脱敏且不误伤关键字()
    {
        var masked = AuditSensitivity.MaskQuery("?password=123456&access_token=abc&keyword=token&api_key=xyz");

        masked.Should().Contain("password=***");
        masked.Should().Contain("access_token=***");
        masked.Should().Contain("api_key=***");
        masked.Should().Contain("keyword=token");
    }

    [Fact]
    public void MaskBody_嵌套对象的口令与令牌被脱敏()
    {
        var masked = AuditSensitivity.MaskBody("""
            {"oldPassword":"abc","nested":{"newPassword":"def","token":"ghi"},"userName":"zhangsan"}
            """);

        masked.Should().Contain("\"oldPassword\":\"***\"");
        masked.Should().Contain("\"newPassword\":\"***\"");
        masked.Should().Contain("\"token\":\"***\"");
        masked.Should().Contain("\"userName\":\"zhangsan\"");
    }

    [Fact]
    public void AuditLog_拒绝修改与删除()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;

        using var db = new ApplicationDbContext(options);
        db.Database.EnsureCreated();

        var entry = new AuditLog { Operation = "test.create", Status = 1 };
        db.AuditLogs.Add(entry);
        db.SaveChanges();

        entry.Tenant = "tampered";
        var updateEx = Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        updateEx.Message.Should().Contain("只可追加");

        db.ChangeTracker.Clear();
        db.AuditLogs.Remove(db.AuditLogs.First());
        var deleteEx = Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        deleteEx.Message.Should().Contain("只可追加");
    }

    [Fact]
    public void SchemaUpgrader_老库补建审计表()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var seed = connection.CreateCommand();
        seed.CommandText = "CREATE TABLE sys_old (Id INTEGER PRIMARY KEY);";
        seed.ExecuteNonQuery();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;
        using var db = new ApplicationDbContext(options);
        SchemaUpgrader.EnsureUpToDate(db);

        using var check = connection.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='sys_audit_log'";
        Convert.ToInt32(check.ExecuteScalar()).Should().Be(1);
    }

    [Fact]
    public async Task 写请求落库_包含脱敏请求体与实体变更快照()
    {
        using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/system/dept",
            new { parentId = 0L, deptName = "审计测试部", orderNum = 1, status = 1 });
        response.EnsureSuccessStatusCode();

        var doc = await QueryAudit(client, "operation=部门管理-新增");
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows");
        rows.GetArrayLength().Should().BeGreaterThan(0);

        var row = rows[0];
        row.GetProperty("method").GetString().Should().Be("POST");
        row.GetProperty("status").GetInt32().Should().Be(1);
        row.GetProperty("body").GetString().Should().Contain("审计测试部");
        row.GetProperty("path").GetString().Should().Contain("/api/system/dept");
        row.GetProperty("userId").GetString().Should().NotBeNullOrEmpty();

        // EF 拦截器记录的 before/after 快照
        var changes = row.GetProperty("changes").GetString()!;
        changes.Should().Contain("create");
        changes.Should().Contain("sys_dept");
        changes.Should().Contain("审计测试部");
    }

    [Fact]
    public async Task 登录失败也留痕且口令脱敏()
    {
        using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/account/login")
        {
            Content = JsonContent.Create(new { userName = "admin", password = "wrong-password-123" })
        };
        request.Headers.Add("X-Test-Anonymous", "1");
        var response = await client.SendAsync(request);
        // UMC 业务失败约定：HTTP 200 + ApiResponse.Code=401
        (await response.Content.ReadAsStringAsync()).Should().Contain("\"code\":401");

        var doc = await QueryAudit(client, "operation=Account.Login&status=0");
        var rows = doc.RootElement.GetProperty("data").GetProperty("rows");
        rows.GetArrayLength().Should().BeGreaterThan(0);

        var body = rows[0].GetProperty("body").GetString()!;
        body.Should().Contain("***");
        body.Should().NotContain("wrong-password-123");
        rows[0].GetProperty("result").GetString().Should().Be("401");
        rows[0].GetProperty("userId").GetString().Should().Be("anonymous");
    }

    [Fact]
    public async Task 审计端点只读_导出CSV带BOM_匿名访问被拒()
    {
        using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();

        var bytes = await client.GetByteArrayAsync("/api/audit/export");
        bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
        System.Text.Encoding.UTF8.GetString(bytes).Should().Contain("EventId,Tenant,System");

        using var anonymousRequest = new HttpRequestMessage(HttpMethod.Get, "/api/audit/list");
        anonymousRequest.Headers.Add("X-Test-Anonymous", "1");
        var denied = await client.SendAsync(anonymousRequest);
        denied.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);

        // 不存在任何删除/更新端点
        var delete = await client.DeleteAsync("/api/audit/1");
        delete.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);
    }

    private static async Task<JsonDocument> QueryAudit(HttpClient client, string query)
    {
        var json = await client.GetStringAsync($"/api/audit/list?{query}");
        return JsonDocument.Parse(json);
    }
}
