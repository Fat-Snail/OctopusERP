using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OctopusMES.Api.Persistence;
using OctopusMES.Api.Services;
using System.Security.Claims;
using System.Text.Encodings.Web;

namespace OctopusMES.Api.Tests;

public class MesTestFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection;

    public MesTestFactory()
    {
        _connection = new SqliteConnection($"Data Source=mes_test_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        _connection.Open();
        // 测试默认：归档截止设为远古（1900-01-01），让 2021/2022 seed 数据保持可写。
        // 归档专项测试可临时覆盖此值。
        GarmentScheduleService.CutoffProvider = () => new DateTime(1900, 1, 1);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Plm:SharedSecret", "mes-test-secret");
        builder.UseSetting("Plm:RetryWorkerEnabled", "false");
        // 测试不真推外部系统：PLM 商品详情链路显式置空，验证降级行为
        builder.UseSetting("Webhooks:PlmBaseUrl", "");
        // 工作台三单匹配降级测试不应依赖本机 FIN 是否恰好运行。
        builder.UseSetting("Webhooks:FinBaseUrl", "");
        builder.UseSetting("Outbox:WorkerEnabled", "false");
        builder.ConfigureServices(services =>
        {
            var descriptor = services.SingleOrDefault(
                s => s.ServiceType == typeof(DbContextOptions<MesDbContext>));
            if (descriptor != null) services.Remove(descriptor);

            services.AddDbContext<MesDbContext>(opt => opt.UseSqlite(_connection));

            services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, MesTestAuthHandler>("Test", _ => { });

            services.PostConfigure<AuthenticationOptions>(o =>
            {
                o.DefaultAuthenticateScheme = "Test";
                o.DefaultChallengeScheme = "Test";
            });

            var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();
            db.Database.EnsureCreated();
            MesDbSeeder.Seed(db);
        });

        builder.UseEnvironment("Test");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }
}

public class MesTestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // RBAC 测试需要匿名与非 admin 角色；默认行为保持历史一致（1=admin，其余=common）。
        if (Request.Headers.ContainsKey("X-Test-Anonymous"))
            return Task.FromResult(AuthenticateResult.NoResult());

        var userIdStr = Request.Headers["X-Test-UserId"].FirstOrDefault() ?? "1";
        var userNameMap = new Dictionary<string, (string name, string email)>
        {
            ["1"] = ("admin", "admin@octopus.com"),
            ["2"] = ("zhangsan", "zhangsan@octopus.com"),
            ["3"] = ("lisi", "lisi@octopus.com"),
        };
        var (name, email) = userNameMap.TryGetValue(userIdStr, out var v)
            ? v : ($"user{userIdStr}", $"user{userIdStr}@test.com");

        var role = Request.Headers["X-Test-Role"].FirstOrDefault()
                   ?? (userIdStr == "1" ? "admin" : "common");
        var claims = new List<Claim>
        {
            new("sub", userIdStr),
            new("name", name),
            new("email", email),
            new(ClaimTypes.Role, role),
        };
        // 字段级权限测试：模拟 UMC JWT 里的 permission claim。
        foreach (var perm in Request.Headers["X-Test-Permission"])
            if (!string.IsNullOrWhiteSpace(perm)) claims.Add(new Claim("permission", perm));
        var identity = new ClaimsIdentity(claims, "Test");
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, "Test");
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
