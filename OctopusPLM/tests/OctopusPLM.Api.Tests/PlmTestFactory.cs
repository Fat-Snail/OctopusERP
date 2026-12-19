using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OctopusPLM.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace OctopusPLM.Api.Tests;

public class PlmTestFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection;

    public PlmTestFactory()
    {
        _connection = new SqliteConnection($"Data Source=plm_test_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // FR-11：测试环境放宽限流，避免 38 个用例共享窗口时被 429 干扰；
        // 专门的限流验收用 PlmLowRateLimitFactory 覆盖为小值。
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RateLimit:PermitLimit"] = "1000",
            ["RateLimit:WindowSeconds"] = "60",
        }));

        builder.ConfigureServices(services =>
        {
            var descriptor = services.SingleOrDefault(
                s => s.ServiceType == typeof(DbContextOptions<PlmDbContext>));
            if (descriptor != null) services.Remove(descriptor);

            services.AddDbContext<PlmDbContext>(opt => opt.UseSqlite(_connection));

            services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(
                    "Test", options => { });

            services.PostConfigure<Microsoft.AspNetCore.Authentication.AuthenticationOptions>(o =>
            {
                o.DefaultAuthenticateScheme = "Test";
                o.DefaultChallengeScheme = "Test";
            });

            var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PlmDbContext>();
            db.Database.EnsureCreated();
            PlmDbSeeder.Seed(db);
        });

        builder.UseEnvironment("Test");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }
}

/// <summary>测试用认证处理器：模拟已登录用户</summary>
public class TestAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder) { }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var userIdStr = Request.Headers["X-Test-UserId"].FirstOrDefault();
        if (userIdStr == null)
            return Task.FromResult(AuthenticateResult.NoResult());
        var userNameMap = new Dictionary<string, (string name, string email)>
        {
            ["1"] = ("admin", "admin@octopus.com"),
            ["2"] = ("zhangsan", "zhangsan@octopus.com"),
            ["3"] = ("lisi", "lisi@octopus.com"),
        };

        var (name, email) = userNameMap.GetValueOrDefault(userIdStr, ("test", "test@test.com"));

        // X-Test-Role 可覆盖角色，专供 RBAC 用例验证「非管理角色被拦」；
        // 默认保持历史行为：1=admin，其余=editor。
        var role = Request.Headers["X-Test-Role"].FirstOrDefault()
                   ?? (userIdStr == "1" ? "admin" : "editor");

        var claims = new List<Claim>
        {
            new("sub", userIdStr),
            new(ClaimTypes.NameIdentifier, userIdStr),
            new("name", name),
            new(ClaimTypes.Name, name),
            new("email", email),
        };

        // X-Test-Role-Claim-Only=1 模拟真实 OIDC token：只带 "role"，不带 ClaimTypes.Role。
        // 用于回归「UMC 发 role claim，RequireRole 却读 ClaimTypes.Role」的错位。
        var roleClaimOnly = Request.Headers["X-Test-Role-Claim-Only"].FirstOrDefault() == "1";
        claims.Add(roleClaimOnly ? new Claim("role", role) : new Claim(ClaimTypes.Role, role));

        var identity = new ClaimsIdentity(claims, "Test");
        var principal = new ClaimsPrincipal(identity);

        // 模拟生产 JwtBearer 的 OnTokenValidated 归一化（真实链路由 RoleClaimNormalizer 完成）
        OctopusCommon.Security.RoleClaimNormalizer.Normalize(principal);

        var ticket = new AuthenticationTicket(principal, "Test");

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = 401;
        return Task.CompletedTask;
    }
}
