using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OctopusOMS.Api.Persistence;
using System.Security.Claims;
using System.Text.Encodings.Web;

namespace OctopusOMS.Api.Tests;

public class OmsTestFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection;

    public OmsTestFactory()
    {
        _connection = new SqliteConnection($"Data Source=oms_test_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // FR-06：测试中禁用库存回写重试后台任务，避免时序干扰断言
        builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Inventory:SyncWorkerEnabled"] = "false",
                // P0 起 appsettings 配了真实 WMS 地址；测试保持隔离，避免真推外部系统
                ["Webhooks:WmsBaseUrl"] = "",
            }));
        builder.ConfigureServices(services =>
        {
            var d = services.SingleOrDefault(s => s.ServiceType == typeof(DbContextOptions<OmsDbContext>));
            if (d != null) services.Remove(d);
            services.AddDbContext<OmsDbContext>(opt => opt.UseSqlite(_connection));
            services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, OmsTestAuthHandler>("Test", _ => { });
            services.PostConfigure<AuthenticationOptions>(o =>
            {
                o.DefaultAuthenticateScheme = "Test";
                o.DefaultChallengeScheme = "Test";
            });
            var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
            db.Database.EnsureCreated();
            OmsDbSeeder.Seed(db);
        });
        builder.UseEnvironment("Test");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }
}

public class OmsTestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var userIdStr = Request.Headers["X-Test-UserId"].FirstOrDefault() ?? "1";
        var claims = new[]
        {
            new Claim("sub", userIdStr),
            new Claim("name", userIdStr == "1" ? "admin" : $"user{userIdStr}"),
            new Claim("role", userIdStr == "1" ? "admin" : "common"),
        };
        var identity = new ClaimsIdentity(claims, "Test");
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, "Test");
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
