using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using OctopusCRM.Api.Persistence;
using OctopusCRM.Api.Services;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// 分布式缓存：Redis（生产）或内存（开发/测试）
var crmRedis = builder.Configuration["Redis:Connection"];
if (!string.IsNullOrWhiteSpace(crmRedis))
{
    builder.Services.AddStackExchangeRedisCache(o =>
    {
        o.Configuration = crmRedis;
        o.InstanceName = builder.Configuration["Redis:InstanceName"] ?? "crm:";
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

builder.Services.AddControllers(o => o.Filters.Add<OctopusCRM.Api.Filters.OperationLogFilter>())
    .AddJsonOptions(opts =>
        opts.JsonSerializerOptions.ReferenceHandler =
            System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// CORS
builder.Services.AddCors(o => o.AddPolicy("CrmPolicy", p =>
    p.WithOrigins("http://localhost:5176")
     .AllowAnyHeader()
     .AllowAnyMethod()
     .AllowCredentials()));

// EF Core SQLite
builder.Services.AddDbContext<CrmDbContext>(opt =>
    opt.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")
                  ?? $"Data Source={GetDbPath("octopus_crm.db")}"));

// JWT Bearer（向 UMC 验证）
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        // 保留原始 claim 名（sub/role/name），否则 JwtBearer 默认把 sub 映射成
        // ClaimTypes.NameIdentifier，导致 FindFirst("sub") 返回 null → userId=0，
        // 门户身份解析（PortalIdentityService）与行级隔离失效。与 Retail/Miniapp 一致。
        o.MapInboundClaims = false;
        o.Authority = builder.Configuration["Jwt:Authority"] ?? "http://localhost:5001";
        o.Audience = builder.Configuration["Jwt:Audience"] ?? "octopus-crm-web";
        o.RequireHttpsMetadata = false;
        o.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
        {
            ValidateAudience = false,
            ValidateIssuer = true,
            ClockSkew = TimeSpan.FromMinutes(5),
        };
    });
// Back-channel 登出：JWT 校验追加「旧令牌撤销」检查（包装已有配置，不改原 lambda）
builder.Services.AddSingleton<Microsoft.Extensions.Options.IPostConfigureOptions<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>, OctopusCommon.Security.BackChannelTokenValidator>();
// OIDC access_token 的 role claim 同步为 ClaimTypes.Role，RequireRole 才能识别真实登录角色
builder.Services.AddSingleton<Microsoft.Extensions.Options.IPostConfigureOptions<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>, OctopusCommon.Security.RoleClaimNormalizer>();
builder.Services.AddAuthorization();

// CRM 本地 RBAC：权限解析读 JWT role claim，依赖 HttpContext。
// 具体服务 + 以基类暴露同一实例，供 OctopusCommon 的 RequirePermissionAttribute 解析。
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<OctopusCRM.Api.Services.CrmPermissionService>();
builder.Services.AddScoped<OctopusCommon.Security.SystemPermissionService>(sp =>
    sp.GetRequiredService<OctopusCRM.Api.Services.CrmPermissionService>());

// Services（Scoped）
builder.Services.AddScoped<CustomerService>();
builder.Services.AddScoped<LeadService>();
builder.Services.AddScoped<InquiryService>();
builder.Services.AddScoped<QuoteService>();
builder.Services.AddScoped<PricingService>();
builder.Services.AddScoped<ContractPricingService>();
builder.Services.AddScoped<ContractService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<OaApprovalClient>();
builder.Services.AddScoped<CustomerCreditService>();
builder.Services.AddScoped<StatsService>();
builder.Services.AddScoped<CustomerScopeService>();
builder.Services.AddScoped<FollowUpReminderService>();
builder.Services.AddScoped<ISalesWorkbenchUpstream, HttpSalesWorkbenchUpstream>();
builder.Services.AddScoped<SalesWorkbenchService>();
builder.Services.AddScoped<PortalIdentityService>();
builder.Services.AddScoped<CrmOutboxService>();
builder.Services.AddHostedService<CrmOutboxWorker>();
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcUserService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcUserService>>(),
    "CRM"));

builder.Services.AddHttpClient();
// MENU_UPGRADE_PLAN P2：UMC 下发菜单（失败回退本地，不锁死用户）
builder.Services.AddSingleton<OctopusCommon.Services.UmcMenuCache>();
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcMenuService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcMenuService>>(),
    "CRM"));
builder.Services.AddScoped<WebhookSender>();
builder.Services.AddScoped<PlmProductService>();

// 限流：固定窗口 100次/分钟/IP
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddFixedWindowLimiter("api", opt =>
    {
        opt.Window = TimeSpan.FromMinutes(1);
        opt.PermitLimit = 100;
        opt.QueueLimit = 0;
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });
});

var app = builder.Build();

// DB init
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
    db.Database.EnsureCreated();
    CrmDbSeeder.Seed(db);

    // 存量数据订正（Seeder 只在空库插入，老库里的历史内容必须靠迁移清理）
    var migLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
        .CreateLogger("CrmDataMigration");
    DataMigrationRunner.Apply(db, msg => migLogger.LogWarning("{Msg}", msg));
}

app.UseMiddleware<OctopusCRM.Api.Middleware.GlobalExceptionMiddleware>();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// 跨系统链路配置可见性：启动 Warning + 运行时可查（网关诊断端点聚合）
var crmLinkLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("CrossSystemStatus");
OctopusCommon.Security.CrossSystemStatus.Register(builder.Configuration, crmLinkLogger, "CRM", "PLM", "Webhooks:PlmBaseUrl");
OctopusCommon.Security.CrossSystemStatus.Register(builder.Configuration, crmLinkLogger, "CRM", "WMS", "Webhooks:WmsBaseUrl");
app.MapGet("/health/cross-system", () => Results.Ok(new
{
    code = 200,
    msg = "ok",
    data = OctopusCommon.Security.CrossSystemStatus.Snapshot("CRM"),
})).AllowAnonymous();
app.UseSwagger();
app.UseSwaggerUI();
app.Use(async (ctx, next) => { ctx.Request.EnableBuffering(); await next(); });
app.UseCors("CrmPolicy");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers().RequireRateLimiting("api");
app.Run();

static string GetDbPath(string fileName)
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "CLAUDE.md")))
        {
            var dataDir = Path.Combine(dir.FullName, "data");
            Directory.CreateDirectory(dataDir);
            return Path.Combine(dataDir, fileName);
        }
        dir = dir.Parent;
    }
    var fallback = Path.Combine(AppContext.BaseDirectory, "data");
    Directory.CreateDirectory(fallback);
    return Path.Combine(fallback, fileName);
}

public partial class Program { }
