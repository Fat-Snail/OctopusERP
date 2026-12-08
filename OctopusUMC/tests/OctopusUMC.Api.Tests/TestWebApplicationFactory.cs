using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OctopusUMC.Infrastructure.Persistence;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// 测试用 WebApplicationFactory：使用 SQLite 内存数据库（共享连接），保持测试结果干净。
/// </summary>
public class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    // 保持连接打开，确保 SQLite 内存库在测试期间不被回收
    private readonly SqliteConnection _connection;

    public TestWebApplicationFactory()
    {
        _connection = new SqliteConnection($"Data Source=umc_test_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            // 移除生产环境的 DbContext 注册。
            // EF 9+ 的 AddDbContext 同时注册 IDbContextOptionsConfiguration，
            // 只删 DbContextOptions 会让生产侧的拦截器配置继续执行，导致审计变更被采集两次。
            var toRemove = services.Where(d =>
                d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>) ||
                (d.ServiceType.IsGenericType &&
                 d.ServiceType.GetGenericTypeDefinition().Name.Contains("IDbContextOptionsConfiguration") &&
                 d.ServiceType.GenericTypeArguments.Contains(typeof(ApplicationDbContext)))).ToList();
            foreach (var descriptor in toRemove) services.Remove(descriptor);

            // 注册测试用 SQLite 内存库（共享连接保持存活��+ OpenIddict
            services.AddDbContext<ApplicationDbContext>((sp, opt) =>
            {
                opt.UseSqlite(_connection);
                opt.UseOpenIddict();
                opt.AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>());
            });

            // 初始化数据库结构和种子数据
            var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Database.EnsureCreated();
            DbSeeder.Seed(db);

            // 替换认证方案：测试环境用 TestAuthHandler，默认以 admin 身份认证
            var authDescriptors = services
                .Where(s => s.ServiceType == typeof(IAuthenticationSchemeProvider) ||
                            s.ServiceType == typeof(IAuthenticationHandlerProvider) ||
                            s.ServiceType.FullName?.StartsWith("Microsoft.AspNetCore.Authentication") == true)
                .ToList();

            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = "TestAuth";
                options.DefaultChallengeScheme = "TestAuth";
            })
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("TestAuth", null);
        });

        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(LogLevel.Warning);
        });

        builder.UseEnvironment("Test");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }
}
