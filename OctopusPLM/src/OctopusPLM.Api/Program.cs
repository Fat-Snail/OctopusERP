using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using OctopusPLM.Infrastructure.Persistence;
using Serilog;
using System.Reflection;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Serilog
builder.Host.UseSerilog((ctx, cfg) => cfg.WriteTo.Console());

// 分布式缓存：Redis（生产）或内存（开发/测试）——P1 热点缓存（plm:category:tree）
var redisConn = builder.Configuration["Redis:Connection"];
if (!string.IsNullOrWhiteSpace(redisConn))
{
    builder.Services.AddStackExchangeRedisCache(o =>
    {
        o.Configuration = redisConn;
        o.InstanceName = builder.Configuration["Redis:InstanceName"] ?? "plm:";
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

builder.Services.AddControllers(options =>
        options.Filters.Add<OctopusPLM.Api.Filters.OperationLogFilter>())
    .AddJsonOptions(opt =>
        opt.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "OctopusPLM API", Version = "v1", Description = "商品生命周期管理系统" });
    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath)) c.IncludeXmlComments(xmlPath);
});

// CORS
builder.Services.AddCors(options =>
    options.AddPolicy("OctopusPolicy", policy =>
        policy.WithOrigins("http://localhost:5175")
              .AllowAnyMethod().AllowAnyHeader().AllowCredentials()));

// OpenIddict JWT 验证（指向 UMC OIDC 发现文档）
builder.Services.AddAuthentication("Bearer")
    .AddJwtBearer("Bearer", options =>
    {
        // 保留原始 claim 名（sub/role/name），与全平台一致；控制器已有 NameIdentifier fallback，
        // 此处统一配置避免后续新增控制器直接用 FindFirst("sub") 时拿到 null。
        options.MapInboundClaims = false;
        options.Authority = builder.Configuration["Oidc:Authority"] ?? "http://localhost:5001";
        options.Audience = "octopus-plm-web";
        options.RequireHttpsMetadata = false;
        var authority = (builder.Configuration["Oidc:Authority"] ?? "http://localhost:5001").TrimEnd('/');
        options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
        {
            ValidateAudience = false,
            ValidateIssuer = true,
            ValidIssuers = new[] { authority, authority + "/" },
            ValidateLifetime = true,
        };
    });

// Back-channel 登出：JWT 校验追加「旧令牌撤销」检查（包装已有配置，不改原 lambda）
builder.Services.AddSingleton<Microsoft.Extensions.Options.IPostConfigureOptions<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>, OctopusCommon.Security.BackChannelTokenValidator>();
// OIDC access_token 的 role claim 同步为 ClaimTypes.Role，RequireRole 才能识别真实登录角色
builder.Services.AddSingleton<Microsoft.Extensions.Options.IPostConfigureOptions<Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerOptions>, OctopusCommon.Security.RoleClaimNormalizer>();
builder.Services.AddAuthorization(options =>
{
    // 只读策略：登录即可
    options.AddPolicy("MaterialView", policy => policy.RequireAuthenticatedUser());
    options.AddPolicy("BomTemplateView", policy => policy.RequireAuthenticatedUser());

    // ── RBAC：写策略全部从 PlmPolicies.Rules 派生。
    // 以前这里逐行硬编码 RequireRole，前端想知道「我能干什么」只能再猜一遍角色名，
    // 两处规则一旦漂移就会出现「按钮显示了但点了 403」。现在策略注册与
    // GET /api/plm/my-perms 共用同一张表，加一条写权限只需在 Rules 里加一行。
    foreach (var rule in OctopusPLM.Api.Services.PlmPolicies.Rules)
    {
        var roles = rule.Roles;
        options.AddPolicy(rule.Policy, policy => policy.RequireRole(roles));
    }
});

// FR-11 限流：固定窗口，参数可由配置覆盖；与其它子系统一致的 100 次/分钟/IP 默认口径。
// 内部/签名机器接口（独立站目录同步、MES 制造同步等）使用独立配额，避免与浏览器页面互相 429。
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    var windowSeconds = builder.Configuration.GetValue("RateLimit:WindowSeconds", 60);
    var permitLimit = builder.Configuration.GetValue("RateLimit:PermitLimit", 100);
    var internalPermitLimit = builder.Configuration.GetValue("RateLimit:InternalPermitLimit", 1200);
    o.AddPolicy("api", ctx =>
    {
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var internalCall = IsInternalApiRequest(ctx.Request.Path.Value);
        return RateLimitPartition.GetFixedWindowLimiter(
            $"{(internalCall ? "internal" : "web")}:{ip}",
            _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromSeconds(windowSeconds),
                PermitLimit = internalCall ? internalPermitLimit : permitLimit,
                QueueLimit = 0,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            });
    });
});

static bool IsInternalApiRequest(string? path)
{
    var p = path ?? string.Empty;
    if (p.Contains("/internal/", StringComparison.OrdinalIgnoreCase)
        || p.EndsWith("/internal", StringComparison.OrdinalIgnoreCase)) return true;
    // MES 拉取已发布制造版本快照（HMAC 签名）：/api/manufacturing/products/{id}/versions/{vid}
    return p.StartsWith("/api/manufacturing/products/", StringComparison.OrdinalIgnoreCase)
        && p.Contains("/versions/", StringComparison.OrdinalIgnoreCase);
}

// EF Core：优先使用 MySQL（ConnectionStrings:DefaultConnection），无则回退 SQLite
var plmConnStr = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddDbContext<PlmDbContext>(opt =>
{
    if (plmConnStr is not null)
        opt.UseMySQL(plmConnStr);
    else
        opt.UseSqlite($"Data Source={GetDbPath("octopus_plm.db")}");
});

// 业务服务
builder.Services.AddScoped<OctopusPLM.Api.Services.CategoryService>();
builder.Services.AddScoped<OctopusPLM.Api.Services.ProductService>();
builder.Services.AddScoped<OctopusPLM.Api.Services.ChannelService>();
builder.Services.AddScoped<OctopusPLM.Api.Services.CrossSystemService>();
builder.Services.AddScoped<OctopusPLM.Api.Services.WmsStockService>();
builder.Services.AddScoped<OctopusPLM.Api.Services.MaterialService>();
builder.Services.AddScoped<OctopusPLM.Api.Services.CategoryBomTemplateService>();
builder.Services.AddScoped<OctopusPLM.Api.Services.ManufacturingBomService>();
// RBAC：权限解析依赖 IHttpContextAccessor 读平台角色 claim
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<OctopusPLM.Api.Services.PlmPermissionService>();

// 向量搜索服务（Singleton：CLIP ONNX Session + 本地向量索引复用，IDisposable 由 DI 托管）
builder.Services.AddHttpClient();
// MENU_UPGRADE_PLAN P2：UMC 下发菜单（失败回退本地，不锁死用户）
builder.Services.AddSingleton<OctopusCommon.Services.UmcMenuCache>();
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcMenuService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcMenuService>>(),
    "PLM"));
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcUserService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcUserService>>(),
    "PLM"));
builder.Services.AddSingleton<OctopusPLM.Api.Services.VectorService>();
builder.Services.AddSingleton<OctopusPLM.Api.Services.ModelDownloadService>();
builder.Services.AddSingleton<OctopusPLM.Api.Services.VectorScanService>();

var app = builder.Build();

// 初始化数据库 + 种子数据
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PlmDbContext>();
    db.Database.EnsureCreated();
    PlmDbSeeder.Seed(db);
    await scope.ServiceProvider.GetRequiredService<OctopusPLM.Api.Services.CategoryBomTemplateService>()
        .InitializeLeafCategoriesAsync(0, "system", CancellationToken.None);
}

// 加载本地向量索引（异步，非阻塞启动）
_ = Task.Run(async () =>
{
    try { await app.Services.GetRequiredService<OctopusPLM.Api.Services.VectorService>().EnsureCollectionAsync(); }
    catch { /* 向量索引不可用时静默忽略，不影响核心业务 */ }
});

app.UseMiddleware<OctopusPLM.Api.Middleware.GlobalExceptionMiddleware>();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// 跨系统链路配置可见性：缺失时启动 Warning，运行时可查 configured 状态（不含密钥）
var plmLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("CrossSystemStatus");
OctopusCommon.Security.CrossSystemStatus.Register(builder.Configuration, plmLogger, "PLM", "WMS", "Webhooks:WmsBaseUrl");
OctopusCommon.Security.CrossSystemStatus.Register(builder.Configuration, plmLogger, "PLM", "CRM", "Webhooks:CrmBaseUrl");
app.MapGet("/health/cross-system", () => Results.Ok(new
{
    code = 200,
    msg = "ok",
    data = OctopusCommon.Security.CrossSystemStatus.Snapshot("PLM"),
})).AllowAnonymous();

app.UseCors("OctopusPolicy");

// 静态文件：上传图片（不需要认证）
var uploadsPath = Path.Combine(AppContext.BaseDirectory, "uploads");
Directory.CreateDirectory(uploadsPath);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(uploadsPath),
    RequestPath = "/uploads",
});

app.UseSwagger();
app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "OctopusPLM v1"));
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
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

// 供测试项目使用
public partial class Program { }
