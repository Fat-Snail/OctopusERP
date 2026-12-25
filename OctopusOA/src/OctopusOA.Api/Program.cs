using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using OctopusOA.Api.Persistence;
using Serilog;
using System.Reflection;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Serilog
builder.Host.UseSerilog((ctx, cfg) => cfg.WriteTo.Console());

// 分布式缓存：Redis（生产）或内存（开发/测试）— 由 Redis:Connection 配置决定
var oaRedis = builder.Configuration["Redis:Connection"];
if (!string.IsNullOrWhiteSpace(oaRedis))
{
    builder.Services.AddStackExchangeRedisCache(o =>
    {
        o.Configuration = oaRedis;
        o.InstanceName = builder.Configuration["Redis:InstanceName"] ?? "oa:";
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

builder.Services.AddControllers(o => o.Filters.Add<OctopusOA.Api.Filters.OperationLogFilter>());
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "OctopusOA API", Version = "v1", Description = "办公自动化系统接口" });
    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath)) c.IncludeXmlComments(xmlPath);
});

// CORS（含 SignalR 跨域，允许所有子系统前端）
builder.Services.AddCors(options =>
    options.AddPolicy("OctopusPolicy", policy =>
        policy.WithOrigins(
                "http://localhost:5173", // UMC.Web
                "http://localhost:5174", // OA.Web
                "http://localhost:5175", // PLM.Web
                "http://localhost:5176", // CRM.Web
                "http://localhost:5177", // WMS.Web
                "http://localhost:5178", // MES.Web
                "http://localhost:5179", // UMC.H5
                "http://localhost:5180"  // OA.H5
              )
              .AllowAnyMethod().AllowAnyHeader().AllowCredentials()));

// OpenIddict JWT 验证（指向 UMC OIDC 发现文档）
builder.Services.AddAuthentication("Bearer")
    .AddJwtBearer("Bearer", options =>
    {
        // 保留原始 claim 名（sub/role/name），与全平台一致；控制器已有 NameIdentifier fallback，
        // 此处统一配置避免后续新增控制器直接用 FindFirst("sub") 时拿到 null。
        options.MapInboundClaims = false;
        options.Authority = builder.Configuration["Oidc:Authority"] ?? "http://localhost:5001";
        options.Audience = "octopus-oa-web";
        options.RequireHttpsMetadata = false;
        options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
        {
            ValidateAudience = false,
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Oidc:Authority"] ?? "http://localhost:5001/",
            ValidateLifetime = true,
        };
        // SignalR WebSocket 从 query string 获取 access_token
        options.Events = new Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                var token = ctx.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && ctx.Request.Path.StartsWithSegments("/hubs"))
                    ctx.Token = token;
                return Task.CompletedTask;
            }
        };
    });

// Back-channel 登出：JWT 校验追加「旧令牌撤销」检查（包装已有配置，不改原 lambda）
builder.Services.AddSingleton<Microsoft.Extensions.Options.IPostConfigureOptions<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>, OctopusCommon.Security.BackChannelTokenValidator>();
// OIDC access_token 的 role claim 同步为 ClaimTypes.Role，RequireRole 才能识别真实登录角色
builder.Services.AddSingleton<Microsoft.Extensions.Options.IPostConfigureOptions<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>, OctopusCommon.Security.RoleClaimNormalizer>();
builder.Services.AddAuthorization();

// EF Core：优先使用 MySQL（ConnectionStrings:DefaultConnection），无则回退 SQLite
var oaConnStr = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddDbContext<OaDbContext>(opt =>
{
    if (oaConnStr is not null)
        opt.UseMySQL(oaConnStr);
    else
        opt.UseSqlite($"Data Source={GetDbPath("octopus_oa.db")}");
});

builder.Services.AddHttpClient();
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcUserService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcUserService>>(),
    "OA"));
// MENU_UPGRADE_PLAN P2：UMC 下发菜单（失败回退本地，不锁死用户）
builder.Services.AddSingleton<OctopusCommon.Services.UmcMenuCache>();
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcMenuService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcMenuService>>(),
    "OA"));
builder.Services.AddHttpContextAccessor();
// OA 本地 RBAC：平台角色(JWT) + OA 角色(SyncUser.OaRoles) → 权限集合
builder.Services.AddScoped<OctopusOA.Api.Services.OaPermissionService>();
builder.Services.AddScoped<OctopusOA.Api.Services.WebhookSender>();
builder.Services.AddSignalR();
builder.Services.AddScoped<OctopusOA.Api.Services.NotificationService>();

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

// 审批中心：图流程引擎（Scoped，跟随 DbContext）
builder.Services.AddScoped<OctopusOA.Api.Workflow.ApproverStrategyRegistry>();
builder.Services.AddScoped<OctopusOA.Api.Workflow.IFlowEngine, OctopusOA.Api.Workflow.FlowEngine>();
// 审批中心扩展点：服务任务处理器 + 事件监听器（二次开发注册在此）
builder.Services.AddScoped<OctopusOA.Api.Workflow.IServiceTaskHandler, OctopusOA.Api.Services.CreateWmsInboundHandler>();
builder.Services.AddScoped<OctopusOA.Api.Workflow.IProcessEventListener, OctopusOA.Api.Services.PurchaseApprovedListener>();
builder.Services.AddScoped<OctopusOA.Api.Workflow.IProcessEventListener, OctopusOA.Api.Services.AttendanceFixListener>();
builder.Services.AddScoped<OctopusOA.Api.Workflow.IProcessEventListener, OctopusOA.Api.Services.ExpenseApprovedListener>();
builder.Services.AddScoped<OctopusOA.Api.Workflow.ServiceTaskHandlerRegistry>();
builder.Services.AddScoped<OctopusOA.Api.Workflow.ProcessEventDispatcher>();

// Services（Scoped，跟随 DbContext）
builder.Services.AddScoped<OctopusOA.Api.Services.ApprovalService>();
builder.Services.AddScoped<OctopusOA.Api.Services.EmployeeService>();
builder.Services.AddScoped<OctopusOA.Api.Services.ContactService>();
builder.Services.AddScoped<OctopusOA.Api.Services.NoticeService>();
builder.Services.AddScoped<OctopusOA.Api.Services.AttendanceService>();
builder.Services.AddScoped<OctopusOA.Api.Services.MeetingService>();
builder.Services.AddScoped<OctopusOA.Api.Services.DashboardService>();
builder.Services.AddHostedService<OctopusOA.Api.Services.ApprovalSlaWorker>();
builder.Services.AddScoped<OctopusOA.Api.Services.OaOutboxService>();
builder.Services.AddHostedService<OctopusOA.Api.Services.OaOutboxWorker>();

var app = builder.Build();

// 初始化数据库 + 种子数据
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<OaDbContext>();
    db.Database.EnsureCreated();
    OaDbSeeder.Seed(db);

    // 存量/示例数据迁移（只执行一次；Seeder 只负责空库）
    var migLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("OaDataMigration");
    DataMigrationRunner.Apply(db, msg => migLogger.LogWarning("{Msg}", msg));
}

app.UseMiddleware<OctopusOA.Api.Middleware.GlobalExceptionMiddleware>();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.Use(async (ctx, next) => { ctx.Request.EnableBuffering(); await next(); });
app.UseCors("OctopusPolicy");
app.UseSwagger();
app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "OctopusOA v1"));
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers().RequireRateLimiting("api");
app.MapHub<OctopusOA.Api.Hubs.NotificationHub>("/hubs/notification");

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

// 供测试项目使用
public partial class Program { }
