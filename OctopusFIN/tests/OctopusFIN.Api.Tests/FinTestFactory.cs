using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OctopusFIN.Api.Persistence;
using System.Security.Claims;
using System.Text.Encodings.Web;

namespace OctopusFIN.Api.Tests;

public class FinTestFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection;

    public FinTestFactory()
    {
        _connection = new SqliteConnection($"Data Source=fin_test_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // 测试环境清空 webhook 验签 secret，直接走"未配置即跳过"分支
        // 同时清空 TaxCloud/ICBC 凭证，确保测试走 Mock 确定性仿真，不触发真实外部调用
        builder.ConfigureAppConfiguration(cfg => cfg.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Webhooks:FinSecret"] = "",
                ["TaxCloud:MercNumber"] = "",
                ["TaxCloud:MerchantKey"] = "",
                ["TaxCloud:BaseUrl"] = "",
                ["TaxCloud:TaxNo"] = "",
                ["ICBC:AppId"] = "",
                ["ICBC:AppSecret"] = "",
                ["ICBC:BaseUrl"] = "",
            }));

        builder.ConfigureServices(services =>
        {
            var descriptor = services.SingleOrDefault(
                s => s.ServiceType == typeof(DbContextOptions<FinDbContext>));
            if (descriptor != null) services.Remove(descriptor);

            services.AddDbContext<FinDbContext>(opt => opt.UseSqlite(_connection));

            // 演示数据基准日 2026-12-18；固定时钟避免「本月/本季度/半年/上年」窗口随真实日历漂移
            services.AddSingleton<TimeProvider>(new FixedTimeProvider(new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero)));

            services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, FinTestAuthHandler>("Test", _ => { });

            services.PostConfigure<AuthenticationOptions>(o =>
            {
                o.DefaultAuthenticateScheme = "Test";
                o.DefaultChallengeScheme = "Test";
            });

            var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
            db.Database.EnsureCreated();
            FinDbSeeder.Seed(db);
        });

        builder.UseEnvironment("Test");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }
}

/// <summary>测试用固定时钟：让依赖「今天」的接口断言不受运行日期影响。</summary>
public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

public class FinTestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // RBAC 测试需要「未登录」与「非 admin 角色」两种场景：
        // 与 UMC/PLM 的 X-Test-* 约定保持一致，用请求头切换身份。
        if (Request.Headers.ContainsKey("X-Test-Anonymous"))
            return Task.FromResult(AuthenticateResult.NoResult());

        var userIdStr = Request.Headers["X-Test-UserId"].FirstOrDefault() ?? "1";
        var role = Request.Headers["X-Test-Role"].FirstOrDefault()
                   ?? (userIdStr == "1" ? "admin" : "common");
        var claims = new[]
        {
            new Claim("sub", userIdStr),
            new Claim("name", userIdStr == "1" ? "admin" : $"user{userIdStr}"),
            new Claim("role", role),
        };
        var identity = new ClaimsIdentity(claims, "Test");
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, "Test");
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
