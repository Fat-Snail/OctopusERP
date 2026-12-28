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
using System.Net;
using System.Security.Claims;
using System.Text.Json;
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
                ["Inventory:LockExpiryWorkerEnabled"] = "false",
                // 跨系统测试使用本地确定性 WMS 契约桩，不访问真实网络。
                ["Webhooks:WmsBaseUrl"] = "http://wms.test",
                ["Webhooks:WmsSecret"] = "wms-shared-secret-dev",
                ["Webhooks:FinBaseUrl"] = "http://fin.test",
                ["Webhooks:FinSecret"] = "fin-shared-secret-dev",
                // 单元测试显式关闭验签；真实跨服务测试会重新设置为共享密钥。
                ["WmsSync:SharedSecret"] = "",
            }));
        builder.ConfigureServices(services =>
        {
            var d = services.SingleOrDefault(s => s.ServiceType == typeof(DbContextOptions<OmsDbContext>));
            if (d != null) services.Remove(d);
            services.AddDbContext<OmsDbContext>(opt => opt.UseSqlite(_connection));
            services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, OmsTestAuthHandler>("Test", _ => { });
            services.AddSingleton<IHttpClientFactory>(new WmsStubHttpClientFactory());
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

/// <summary>
/// OMS 测试用 WMS 契约桩。返回结构必须与 WMS 的真实响应一致，从而让下推路径
/// 在单服务测试中也能验证对响应码、出库单 ID 的处理，而不是静默放过网络调用。
/// </summary>
public sealed class WmsStubHttpClientFactory : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(new WmsStubHandler(), disposeHandler: false);

    private sealed class WmsStubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // 用于验证“WMS 拒绝/不可用时不推进订单状态”的失败契约。
            if (request.RequestUri?.Host == "wms.fail")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
                });
            }

            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            object payload;
            if (path.EndsWith("/api/webhook/oms-create-outbound", StringComparison.Ordinal))
            {
                payload = new
                {
                    code = 200,
                    msg = "出库单已就绪",
                    data = new { outboundId = 987654L, outboundCode = "OUT-WMS-STUB", status = "pending" },
                };
            }
            else if (path.EndsWith("/api/webhook/aftersale", StringComparison.Ordinal))
            {
                payload = new { code = 200, msg = "售后联动已处理", data = new { } };
            }
            else if (path.EndsWith("/api/webhook/oms/refund-completed", StringComparison.Ordinal))
            {
                payload = new { code = 200, msg = "退款已入账", data = new { voucherNo = "V-OMS-REFUND-STUB" } };
            }
            else
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }
}

public class OmsTestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // RBAC 测试需要匿名与非 admin 角色；默认行为保持历史一致。
        if (Request.Headers.ContainsKey("X-Test-Anonymous"))
            return Task.FromResult(AuthenticateResult.NoResult());

        var userIdStr = Request.Headers["X-Test-UserId"].FirstOrDefault() ?? "1";
        var role = Request.Headers["X-Test-Role"].FirstOrDefault()
                   ?? (userIdStr == "1" ? "admin" : "common");
        var claims = new List<Claim>
        {
            new("sub", userIdStr),
            new("name", userIdStr == "1" ? "admin" : $"user{userIdStr}"),
        };
        // 支持逗号分隔多角色（如真实李四 = editor + yiyi_sales）；单角色行为保持不变
        foreach (var r in role.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            claims.Add(new Claim("role", r));
        // 字段级权限测试：模拟 UMC JWT 里的 permission claim。
        foreach (var perm in Request.Headers["X-Test-Permission"])
            if (!string.IsNullOrWhiteSpace(perm)) claims.Add(new Claim("permission", perm));
        var identity = new ClaimsIdentity(claims, "Test");
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, "Test");
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
