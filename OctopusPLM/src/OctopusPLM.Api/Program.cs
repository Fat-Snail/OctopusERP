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

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("MaterialView", policy => policy.RequireAuthenticatedUser());
    options.AddPolicy("MaterialManage", policy => policy.RequireRole("admin", "editor"));
    options.AddPolicy("BomTemplateView", policy => policy.RequireAuthenticatedUser());
    options.AddPolicy("BomTemplateManage", policy => policy.RequireRole("admin", "editor"));
    options.AddPolicy("BomTemplateApply", policy => policy.RequireRole("admin", "editor"));
    options.AddPolicy("BomTemplateExtract", policy => policy.RequireRole("admin", "editor"));

    // ── RBAC 补齐：商品/类目/渠道/模型管理此前只有类级 [Authorize]，
    // 任何登录用户（含 common）都能写主数据、发布商品、改渠道映射。
    // 沿用已有的「命名策略 + 平台角色」方式，不另造权限体系。
    options.AddPolicy("ProductManage", policy => policy.RequireRole("admin", "editor"));
    options.AddPolicy("ProductReview", policy => policy.RequireRole("admin", "editor"));
    options.AddPolicy("CategoryManage", policy => policy.RequireRole("admin", "editor"));
    options.AddPolicy("ChannelManage", policy => policy.RequireRole("admin", "editor"));
    // 模型下载属于运维动作，只给 admin
    options.AddPolicy("VectorAdmin", policy => policy.RequireRole("admin"));
});

// FR-11 限流：固定窗口，参数可由配置覆盖；与其它子系统一致的 100 次/分钟/IP 默认口径
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddFixedWindowLimiter("api", opt =>
    {
        opt.Window = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimit:WindowSeconds", 60));
        opt.PermitLimit = builder.Configuration.GetValue("RateLimit:PermitLimit", 100);
        opt.QueueLimit = 0;
        opt.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });
});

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

// 向量搜索服务（Singleton：CLIP ONNX Session + Qdrant 客户端复用，IDisposable 由 DI 托管）
builder.Services.AddHttpClient();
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

// 确保 Qdrant collection 存在（异步，非阻塞启动）
_ = Task.Run(async () =>
{
    try { await app.Services.GetRequiredService<OctopusPLM.Api.Services.VectorService>().EnsureCollectionAsync(); }
    catch { /* Qdrant 不可用时静默忽略 */ }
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
