using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using OctopusOMS.Api.Channels;
using OctopusOMS.Api.Persistence;
using OctopusOMS.Api.Services;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// 分布式缓存：Redis（生产）或内存（开发/测试）
var omsRedis = builder.Configuration["Redis:Connection"];
if (!string.IsNullOrWhiteSpace(omsRedis))
{
    builder.Services.AddStackExchangeRedisCache(o =>
    {
        o.Configuration = omsRedis;
        o.InstanceName = builder.Configuration["Redis:InstanceName"] ?? "oms:";
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

builder.Services.AddControllers(o => o.Filters.Add<OctopusOMS.Api.Filters.OperationLogFilter>())
    .AddJsonOptions(opts =>
        opts.JsonSerializerOptions.ReferenceHandler =
            System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddCors(o => o.AddPolicy("OmsPolicy", p =>
    p.WithOrigins("http://localhost:5183").AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

builder.Services.AddDbContext<OmsDbContext>(opt =>
    opt.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")
                  ?? $"Data Source={GetDbPath("octopus_oms.db")}"));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        // 保留原始 claim 名，避免 sub 被映射成 ClaimTypes.NameIdentifier 导致 FindFirst("sub") 失效。
        o.MapInboundClaims = false;
        o.Authority = builder.Configuration["Jwt:Authority"] ?? "http://localhost:5001";
        o.Audience = builder.Configuration["Jwt:Audience"] ?? "octopus-oms-web";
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

// OMS 本地 RBAC：权限解析读 JWT role claim，依赖 HttpContext。
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<OctopusOMS.Api.Services.OmsPermissionService>();
builder.Services.AddScoped<OctopusCommon.Security.SystemPermissionService>(sp =>
    sp.GetRequiredService<OctopusOMS.Api.Services.OmsPermissionService>());

builder.Services.AddHttpClient();
builder.Services.AddScoped<IFulfillmentUpstreamClient, HttpFulfillmentUpstreamClient>();
builder.Services.AddScoped<FulfillmentEnrichmentService>();
// MENU_UPGRADE_PLAN P2：UMC 下发菜单（失败回退本地，不锁死用户）
builder.Services.AddSingleton<OctopusCommon.Services.UmcMenuCache>();
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcMenuService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcMenuService>>(),
    "OMS"));
// V2 P1：操作人展示统一从 UMC 读取（只读、3s 超时、失败降级为「未知用户」）
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcUserService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcUserService>>(),
    "OMS"));
// V2 P2：订单/售后明细读取 PLM 商品详情（只读聚合，不改主数据）
builder.Services.AddScoped(sp => new OctopusCommon.Services.PlmProductService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.PlmProductService>>(),
    "OMS"));
// 淘宝开放平台（TOP）：凭证缺失时自动仿真；填入 AppKey/AppSecret/Session 即切换真实 API
builder.Services.AddHttpClient(nameof(TaobaoAdapter), c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.Configure<TaobaoOptions>(builder.Configuration.GetSection("Taobao"));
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

builder.Services.AddScoped<OrderRuleService>();
builder.Services.AddScoped<RiskService>();
builder.Services.AddScoped<InventoryRuleService>();
builder.Services.AddScoped<OrderLockService>();
builder.Services.AddScoped<OrderLockQueryService>();
builder.Services.AddScoped<OrderLockWmsQueryService>();
builder.Services.AddHostedService<OrderLockExpiryWorker>();
builder.Services.AddScoped<InventorySyncService>();
builder.Services.AddScoped<InventorySyncRetryCoordinator>();
builder.Services.AddScoped<IInventorySyncAlertSink, InventorySyncAlertSink>();
builder.Services.AddHostedService<InventorySyncRetryWorker>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<OrderSplitMergeService>();
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<AfterSaleService>();
builder.Services.AddScoped<AfterSaleWebhookService>();
builder.Services.AddScoped<AfterSaleFinanceClient>();

// ── P2 渠道适配层：Mock 沙箱先行，真实平台凭证到位后按 IChannelAdapter 契约注册 ──
builder.Services.AddSingleton<MockChannelAdapter>();
builder.Services.AddSingleton<IChannelAdapter>(sp => sp.GetRequiredService<MockChannelAdapter>());
builder.Services.AddSingleton<TaobaoAdapter>();
builder.Services.AddSingleton<IChannelAdapter>(sp => sp.GetRequiredService<TaobaoAdapter>());
// FR-17：拼多多 / 抖音小店 adapter（仿真模式，凭证到位后接真实开放平台 API）
builder.Services.AddSingleton<PddChannelAdapter>();
builder.Services.AddSingleton<IChannelAdapter>(sp => sp.GetRequiredService<PddChannelAdapter>());
builder.Services.AddSingleton<DouyinChannelAdapter>();
builder.Services.AddSingleton<IChannelAdapter>(sp => sp.GetRequiredService<DouyinChannelAdapter>());
// FR-16：京东 JOS adapter（仿真模式，凭证到位后切真实 API）
builder.Services.AddSingleton<JosChannelAdapter>();
builder.Services.AddSingleton<IChannelAdapter>(sp => sp.GetRequiredService<JosChannelAdapter>());
// CB-18：跨境平台 adapter（Amazon / Shopify / TikTok / Temu，仿真模式）
builder.Services.AddSingleton<AmazonChannelAdapter>();
builder.Services.AddSingleton<IChannelAdapter>(sp => sp.GetRequiredService<AmazonChannelAdapter>());
builder.Services.AddSingleton<ShopifyChannelAdapter>();
builder.Services.AddSingleton<IChannelAdapter>(sp => sp.GetRequiredService<ShopifyChannelAdapter>());
builder.Services.AddSingleton<TikTokChannelAdapter>();
builder.Services.AddSingleton<IChannelAdapter>(sp => sp.GetRequiredService<TikTokChannelAdapter>());
builder.Services.AddSingleton<TemuChannelAdapter>();
builder.Services.AddSingleton<IChannelAdapter>(sp => sp.GetRequiredService<TemuChannelAdapter>());
builder.Services.AddSingleton<ChannelAdapterFactory>();
builder.Services.AddScoped<ChannelSyncService>();
builder.Services.AddScoped<TrackingWebhookService>();
builder.Services.AddScoped<IInventoryPushClient>(sp => sp.GetRequiredService<ChannelSyncService>());

// CB-39：OTel Traces + Metrics；无 OTLP endpoint 时静默跳过，测试环境不注册。
if (!builder.Environment.IsEnvironment("Test"))
{
    builder.Services.AddOpenTelemetry()
        .ConfigureResource(r => r.AddService(serviceName: "octopus-oms"))
        .WithTracing(t => t
            .AddAspNetCoreInstrumentation(o => o.Filter = ctx =>
                !ctx.Request.Path.StartsWithSegments("/health"))
            .AddHttpClientInstrumentation()
            .AddOtlpExporter())
        .WithMetrics(m => m
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddRuntimeInstrumentation()
            .AddOtlpExporter());
}

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<OmsDbContext>();
    db.Database.EnsureCreated();
    OmsDbSeeder.Seed(db);
}

app.UseMiddleware<OctopusOMS.Api.Middleware.GlobalExceptionMiddleware>();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// 跨系统链路配置可见性（P0）：缺失时启动 Warning，运行时可查 configured 状态
var omsLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("CrossSystemStatus");
OctopusCommon.Security.CrossSystemStatus.Register(builder.Configuration, omsLogger, "OMS", "WMS", "Webhooks:WmsBaseUrl");
app.MapGet("/health/cross-system", () => Results.Ok(new
{
    code = 200,
    msg = "ok",
    data = OctopusCommon.Security.CrossSystemStatus.Snapshot("OMS"),
})).AllowAnonymous();
app.Use(async (ctx, next) => { ctx.Request.EnableBuffering(); await next(); });
app.UseSwagger();
app.UseSwaggerUI();
app.UseCors("OmsPolicy");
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
