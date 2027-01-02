using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using OctopusMES.Api.Persistence;
using OctopusMES.Api.Services;
using OctopusMES.Api.Services.PlmSync;
using OctopusMES.Api.Services.Scheduling;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// 分布式缓存：Redis（生产）或内存（开发/测试）
var mesRedis = builder.Configuration["Redis:Connection"];
if (!string.IsNullOrWhiteSpace(mesRedis))
{
    builder.Services.AddStackExchangeRedisCache(o =>
    {
        o.Configuration = mesRedis;
        o.InstanceName = builder.Configuration["Redis:InstanceName"] ?? "mes:";
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

builder.Services.AddControllers(o => o.Filters.Add<OctopusMES.Api.Filters.OperationLogFilter>())
    .AddJsonOptions(opts =>
        opts.JsonSerializerOptions.ReferenceHandler =
            System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// CORS
builder.Services.AddCors(o => o.AddPolicy("MesPolicy", p =>
    p.WithOrigins("http://localhost:5178")
     .AllowAnyHeader()
     .AllowAnyMethod()
     .AllowCredentials()));

// EF Core SQLite
builder.Services.AddDbContext<MesDbContext>(opt =>
    opt.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")
                  ?? $"Data Source={GetDbPath("octopus_mes.db")}"));

// JWT Bearer（向 UMC 验证）
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        // 保留原始 claim 名（sub/role/name），避免 sub 被映射成 ClaimTypes.NameIdentifier
        // 导致 FindFirst("sub") 返回 null、供应商门户身份解析与行级隔离失效。
        o.MapInboundClaims = false;
        o.Authority = builder.Configuration["Jwt:Authority"] ?? "http://localhost:5001";
        o.Audience = builder.Configuration["Jwt:Audience"] ?? "octopus-mes-web";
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
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("PlmSyncView", policy => policy.RequireAuthenticatedUser());
    options.AddPolicy("PlmSyncRetry", policy => policy.RequireRole("admin"));
    options.AddPolicy("PlmSyncForce", policy => policy.RequireRole("admin"));
    options.AddPolicy("ProductionOrderVersionSwitch", policy => policy.RequireRole("admin"));
});

// MES 本地 RBAC：命名策略继续用（PlmSync*/ProductionOrderVersionSwitch），
// 模块级写权限走 OctopusCommon 的 [RequirePermission] + 下面的解析服务。
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<OctopusMES.Api.Services.MesPermissionService>();
builder.Services.AddScoped<OctopusCommon.Security.SystemPermissionService>(sp =>
    sp.GetRequiredService<OctopusMES.Api.Services.MesPermissionService>());

builder.Services.AddHttpClient();
// MENU_UPGRADE_PLAN P2：UMC 下发菜单（失败回退本地，不锁死用户）
builder.Services.AddSingleton<OctopusCommon.Services.UmcMenuCache>();
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcMenuService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcMenuService>>(),
    "MES"));
// V2 P1：操作人展示统一从 UMC 读取（只读、3s 超时、失败降级为「未知用户」）
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcUserService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcUserService>>(),
    "MES"));
builder.Services.AddScoped<WebhookSender>();
builder.Services.AddScoped<PlmProductService>();
builder.Services.AddScoped<IOaFlowClient, HttpOaFlowClient>();
builder.Services.AddScoped<IPlmSyncAlertSink, PlmSyncAlertSink>();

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

// Services（Scoped）
builder.Services.AddScoped<SupplierService>();
builder.Services.AddScoped<PurchaseOrderService>();
builder.Services.AddScoped<PurchaseRequisitionService>();
builder.Services.AddScoped<PortalIdentityService>();
builder.Services.AddScoped<WorkOrderService>();
builder.Services.AddScoped<OctopusMES.Api.Services.MesOutboxService>();
builder.Services.AddHostedService<OctopusMES.Api.Services.MesOutboxWorker>();
builder.Services.AddScoped<MesStatsService>();
builder.Services.AddScoped<GarmentScheduleService>();
builder.Services.AddScoped<GarmentTeamService>();
builder.Services.AddScoped<ProductionOrderService>();
builder.Services.AddScoped<IMrpUpstreamClient, HttpMrpUpstreamClient>();
builder.Services.AddScoped<MesMrpService>();
builder.Services.AddScoped<ResourceCalendarService>();
builder.Services.AddSingleton<CapacityCalculator>();
builder.Services.AddSingleton<ConflictDetector>();
builder.Services.AddScoped<SchedulingService>();
builder.Services.AddScoped<ProductionScheduleQueryService>();
builder.Services.AddScoped<KittingBomQueryService>();
builder.Services.AddScoped<PlmProductSyncService>();
builder.Services.AddScoped<OctopusMES.Api.Services.PlmSync.IPlmManufacturingClient, OctopusMES.Api.Services.PlmSync.PlmManufacturingClient>();
builder.Services.AddScoped<OctopusMES.Api.Services.PlmSync.PlmManufacturingSyncService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<OctopusMES.Api.Services.PlmSync.PlmSyncRetryCoordinator>();
builder.Services.AddHostedService<OctopusMES.Api.Services.PlmSync.PlmSyncRetryWorker>();
// YE-34：盲盒采购询价 / 模具 / 里程碑 / IQC / 绩效 / 工作台
builder.Services.AddScoped<RfqService>();
builder.Services.AddScoped<ToolingService>();
builder.Services.AddScoped<MilestoneService>();
builder.Services.AddScoped<IqcService>();
builder.Services.AddScoped<SupplierScorecardService>();
builder.Services.AddScoped<WorkbenchService>();

var app = builder.Build();

// DB init
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MesDbContext>();
    db.Database.EnsureCreated();
    MesDbSeeder.Seed(db);

    // 存量数据订正：Seeder 只在空库插入，老库里的历史内容（如真实姓名）必须靠迁移清理
    var migLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
        .CreateLogger("MesDataMigration");
    MesDataMigrationRunner.Apply(db, migLogger);
}

// 启用请求体 buffering 以便 Webhook 控制器可以读取原始 body 验证 HMAC
app.Use(async (ctx, next) => { ctx.Request.EnableBuffering(); await next(); });

app.UseMiddleware<OctopusMES.Api.Middleware.GlobalExceptionMiddleware>();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// 跨系统链路配置可见性：启动 Warning + 运行时可查（网关诊断端点聚合）
var mesLinkLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("CrossSystemStatus");
OctopusCommon.Security.CrossSystemStatus.Register(builder.Configuration, mesLinkLogger, "MES", "PLM", "Webhooks:PlmBaseUrl");
OctopusCommon.Security.CrossSystemStatus.Register(builder.Configuration, mesLinkLogger, "MES", "WMS", "Webhooks:WmsBaseUrl");
app.MapGet("/health/cross-system", () => Results.Ok(new
{
    code = 200,
    msg = "ok",
    data = OctopusCommon.Security.CrossSystemStatus.Snapshot("MES"),
})).AllowAnonymous();
app.UseSwagger();
app.UseSwaggerUI();
app.UseCors("MesPolicy");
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
