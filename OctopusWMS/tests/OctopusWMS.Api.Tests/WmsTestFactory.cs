using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OctopusWMS.Api.Persistence;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace OctopusWMS.Api.Tests;

public class WmsTestFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection;

    public WmsTestFactory()
    {
        _connection = new SqliteConnection($"Data Source=wms_test_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // P0 起 appsettings 配了真实跨系统地址；测试环境保持隔离，避免真推外部系统，
        // 同时保留显式覆盖配置的测试能力（如推送成功路径）。
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Webhooks:OmsBaseUrl"] = "",
            // FIN 使用确定性契约桩；过账只有在 FIN 确认成功后才能改变 WMS 状态。
            ["Webhooks:FinBaseUrl"] = "http://fin.test",
            ["Webhooks:FinSecret"] = "fin-shared-secret-dev",
            ["Webhooks:PlmBaseUrl"] = "",
            ["Outbox:WorkerEnabled"] = "false",
        }));

        builder.ConfigureServices(services =>
        {
            var descriptor = services.SingleOrDefault(
                s => s.ServiceType == typeof(DbContextOptions<WmsDbContext>));
            if (descriptor != null) services.Remove(descriptor);

            services.AddDbContext<WmsDbContext>(opt => opt.UseSqlite(_connection));

            services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, WmsTestAuthHandler>("Test", _ => { });
            services.AddSingleton<IHttpClientFactory>(new WmsFinStubHttpClientFactory());

            services.PostConfigure<AuthenticationOptions>(o =>
            {
                o.DefaultAuthenticateScheme = "Test";
                o.DefaultChallengeScheme = "Test";
            });

            var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
            db.Database.EnsureCreated();
            WmsDbSeeder.Seed(db);
        });

        builder.UseEnvironment("Test");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }
}

/// <summary>WMS 测试默认 FIN 契约桩；需要验证失败路径的测试会用自己的捕获/失败实现覆盖。</summary>
public sealed class WmsFinStubHttpClientFactory : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(new FinStubHandler(), disposeHandler: false);

    private sealed class FinStubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Host == "fin.fail")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                });
            }
            var path = request.RequestUri?.AbsolutePath ?? "";
            if (path == "/api/internal/vouchers" || path == "/api/webhook/mes/purchase-received"
                || path == "/api/webhook/wms-cogs" || path == "/api/webhook/wms-return-cogs")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"code":200,"msg":"ok","data":{}}""", Encoding.UTF8, "application/json"),
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            });
        }
    }
}

public class WmsTestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // RBAC 测试需要匿名与非 admin 角色：沿用其它系统的 X-Test-* 约定。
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
        var claimList = new List<Claim>
        {
            new("sub", userIdStr),
            new("name", name),
            new("email", email),
            new("role", role),
        };
        // P3：模拟 UMC token 下发的 permission claim（逗号分隔）
        var permsHeader = Request.Headers["X-Test-Permissions"].FirstOrDefault();
        if (!string.IsNullOrEmpty(permsHeader))
            foreach (var p in permsHeader.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                claimList.Add(new Claim("permission", p));
        var identity = new ClaimsIdentity(claimList, "Test");
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, "Test");
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
