using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using OctopusWMS.Api.CrossBorder;
using OctopusWMS.Api.Persistence;
using OctopusWMS.Api.Services;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// 分布式缓存：Redis（生产）或内存（开发/测试）
var wmsRedis = builder.Configuration["Redis:Connection"];
if (!string.IsNullOrWhiteSpace(wmsRedis))
{
    builder.Services.AddStackExchangeRedisCache(o =>
    {
        o.Configuration = wmsRedis;
        o.InstanceName = builder.Configuration["Redis:InstanceName"] ?? "wms:";
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

builder.Services.AddControllers(o => o.Filters.Add<OctopusWMS.Api.Filters.OperationLogFilter>())
    .AddJsonOptions(opts =>
        opts.JsonSerializerOptions.ReferenceHandler =
            System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// CORS
builder.Services.AddCors(o => o.AddPolicy("WmsPolicy", p =>
    p.WithOrigins("http://localhost:5177")
     .AllowAnyHeader()
     .AllowAnyMethod()
     .AllowCredentials()));

// EF Core SQLite
builder.Services.AddDbContext<WmsDbContext>(opt =>
    opt.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")
                  ?? $"Data Source={GetDbPath("octopus_wms.db")}"));

// JWT Bearer（向 UMC 验证）
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        // 保留原始 claim 名，避免 sub 被映射成 ClaimTypes.NameIdentifier 导致 FindFirst("sub") 失效。
        o.MapInboundClaims = false;
        o.Authority = builder.Configuration["Jwt:Authority"] ?? "http://localhost:5001";
        o.Audience = builder.Configuration["Jwt:Audience"] ?? "octopus-wms-web";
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

// WMS 本地 RBAC：权限解析读 JWT role claim，依赖 HttpContext。
// 具体服务 + 以基类暴露同一实例，供 OctopusCommon 的 RequirePermissionAttribute 解析。
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<OctopusWMS.Api.Services.WmsPermissionService>();
builder.Services.AddScoped<OctopusCommon.Security.SystemPermissionService>(sp =>
    sp.GetRequiredService<OctopusWMS.Api.Services.WmsPermissionService>());

builder.Services.AddHttpClient();
// V2 P1：操作人展示统一从 UMC 读取（只读、3s 超时、失败降级为「未知用户」）
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcUserService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcUserService>>(),
    "WMS"));
// V2：UMC 数据范围/字段策略短时缓存（诊断端点回源用，失败不缓存）
builder.Services.AddSingleton<OctopusWMS.Api.Services.UmcPolicyCache>();
// MENU_UPGRADE_PLAN P1：UMC 下发菜单（失败回退本地，不锁死用户）
builder.Services.AddSingleton<OctopusCommon.Services.UmcMenuCache>();
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcMenuService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcMenuService>>(),
    "WMS"));
builder.Services.AddScoped<WebhookSender>();

// 限流：固定窗口，按请求来源分流（同一 IP 下浏览器与机器调用互不挤占）
// - 内部/签名机器接口（/api/internal/**、/api/inventory/by-product/{id}/detail）：1200 次/分钟，供独立站同步、子系统互调
// - 其余业务接口：100 次/分钟
// 之前全部共用 100 次/分钟/IP：独立站同步一轮就要拉 60+ 个商品的库存明细，会把浏览器流量一起挤出配额。
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("api", ctx =>
    {
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var internalCall = IsInternalApiRequest(ctx.Request.Path.Value);
        return RateLimitPartition.GetFixedWindowLimiter(
            $"{(internalCall ? "internal" : "web")}:{ip}",
            _ => new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(1),
                PermitLimit = internalCall ? 1200 : 100,
                QueueLimit = 0,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            });
    });
});

static bool IsInternalApiRequest(string? path)
{
    var p = path ?? string.Empty;
    return p.StartsWith("/api/internal", StringComparison.OrdinalIgnoreCase)
        || p.Contains("/internal/", StringComparison.OrdinalIgnoreCase)
        // 签名库存明细：独立站同步 / PLM 详情页实时仓储（机器调用）
        || (p.StartsWith("/api/inventory/by-product/", StringComparison.OrdinalIgnoreCase)
            && p.EndsWith("/detail", StringComparison.OrdinalIgnoreCase));
}

// Services（Scoped）
builder.Services.AddScoped<WarehouseService>();
builder.Services.AddScoped<CustomsProductService>();
builder.Services.AddScoped<SkuMappingService>();
builder.Services.AddScoped<HeadwayService>();
builder.Services.AddScoped<AsnService>();
builder.Services.AddScoped<StockLedgerService>();
builder.Services.AddScoped<CrossBorderStockService>();
builder.Services.AddScoped<FulfillmentRouteService>();
builder.Services.AddScoped<ShippingLabelService>();
builder.Services.AddScoped<TrackingService>();
builder.Services.AddScoped<MeasurementService>();
builder.Services.AddScoped<CurrencyService>();
builder.Services.AddScoped<PackingService>();
builder.Services.AddScoped<SerialLabelService>();
builder.Services.AddScoped<CustomsDocumentService>();
builder.Services.AddScoped<TaxService>();
builder.Services.AddScoped<ComplianceService>();
builder.Services.AddScoped<CustomsClearanceService>();
builder.Services.AddScoped<InventoryService>();
builder.Services.AddScoped<IBomSource, MesBomSource>();
builder.Services.AddScoped<KittingService>();
builder.Services.AddScoped<InboundService>();
builder.Services.AddScoped<OutboundService>();
builder.Services.AddScoped<WmsOutboxService>();
builder.Services.AddHostedService<WmsOutboxWorker>();
builder.Services.AddScoped<OmsOutboundIntakeService>();
builder.Services.AddScoped<PurchaseInboundIntakeService>();
builder.Services.AddScoped<OutboundCustomsInfoService>();
builder.Services.AddScoped<StocktakeService>();
builder.Services.AddScoped<WmsStatsService>();
builder.Services.AddScoped<CrossBorderDashboardService>();
builder.Services.AddScoped<DocumentService>();
builder.Services.AddScoped<WmsAuditService>();
builder.Services.AddScoped<BillingService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<DataScopeService>();
builder.Services.AddScoped<QcService>();
builder.Services.AddScoped<OutboundInterceptService>();
builder.Services.AddScoped<ReplenishmentService>();
builder.Services.AddScoped(sp => new OctopusCommon.Services.PlmProductService(
    sp.GetRequiredService<IHttpClientFactory>(),
    sp.GetRequiredService<IConfiguration>(),
    sp.GetRequiredService<ILogger<OctopusCommon.Services.PlmProductService>>(),
    "WMS"));
builder.Services.AddScoped<InventoryPushService>();
builder.Services.AddScoped<OmsOrderLockClient>();
builder.Services.AddScoped<RmaService>();
builder.Services.AddScoped<AfterSaleSyncService>();
builder.Services.AddScoped<MovementService>();
builder.Services.AddScoped<FabricArrivalService>();

// YE-35 生产仓域（仓库主管蔡明）：上架 / 齐套发料 / 线边补料 / 退料余料 / 循环盘点 / 看板。
builder.Services.AddScoped<PutawayService>();
builder.Services.AddScoped<ProductionPickingService>();
builder.Services.AddScoped<LineSideService>();
builder.Services.AddScoped<MaterialReturnService>();
builder.Services.AddScoped<RemnantService>();
builder.Services.AddScoped<CycleCountService>();
builder.Services.AddScoped<ProductionBoardService>();

// CB-41 跨境仿真沙箱：默认 simulated；live 模式使用显式失败的占位实现，避免仿真数据被当成真实回执。
// 实现按 Options 在解析时选择，配置覆盖（测试/环境变量）可即时生效。
// FIX-04：凭证完整性由 LiveCredentialValidator 手动校验并在 diagnostics 暴露缺失项；
// 不注册 IValidateOptions / ValidateOnStart——否则 IOptions.Value 访问即抛异常，会拖垮整个 WMS（含非跨境功能），
// 也让 diagnostics 无法报告状态。live 通道的 fail-fast 由 HttpLiveClient.ValidateEndpoint 在调用时保证（绝不回退 simulated）。
builder.Services.AddOptions<CrossBorderOptions>()
    .Bind(builder.Configuration.GetSection("CrossBorder"));
builder.Services.AddSingleton<HttpLiveClient>();
builder.Services.AddSingleton<SimulatedChannelAdapter>();
builder.Services.AddSingleton<SimulatedShippingProvider>();
builder.Services.AddSingleton<SimulatedCustomsProvider>();
builder.Services.AddSingleton<LiveChannelAdapter>();
builder.Services.AddSingleton<LiveShippingProvider>();
builder.Services.AddSingleton<LiveCustomsProvider>();
static bool IsLive(CrossBorderOptions o) => o.IsLive;
builder.Services.AddSingleton<IChannelAdapter>(sp =>
    IsLive(sp.GetRequiredService<IOptions<CrossBorderOptions>>().Value)
        ? sp.GetRequiredService<LiveChannelAdapter>() : sp.GetRequiredService<SimulatedChannelAdapter>());
builder.Services.AddSingleton<IShippingProvider>(sp =>
    IsLive(sp.GetRequiredService<IOptions<CrossBorderOptions>>().Value)
        ? sp.GetRequiredService<LiveShippingProvider>() : sp.GetRequiredService<SimulatedShippingProvider>());
builder.Services.AddSingleton<ICustomsProvider>(sp =>
    IsLive(sp.GetRequiredService<IOptions<CrossBorderOptions>>().Value)
        ? sp.GetRequiredService<LiveCustomsProvider>() : sp.GetRequiredService<SimulatedCustomsProvider>());

// CB-39：OTel Traces + Metrics；无 OTLP endpoint 时静默跳过，测试环境不注册。
if (!builder.Environment.IsEnvironment("Test"))
{
    builder.Services.AddOpenTelemetry()
        .ConfigureResource(r => r.AddService(serviceName: "octopus-wms"))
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

// DB init
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<WmsDbContext>();
    db.Database.EnsureCreated();

    WmsDbSeeder.Seed(db);


    // 存量数据订正（Seeder 只在空库插入，老库里的历史内容必须靠迁移清理）

    var migLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()

        .CreateLogger("WmsDataMigration");

    DataMigrationRunner.Apply(db, msg => migLogger.LogWarning("{Msg}", msg));
}

app.UseMiddleware<OctopusWMS.Api.Middleware.GlobalExceptionMiddleware>();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// 跨系统链路配置可见性（P0）：缺失时启动 Warning，运行时可查 configured 状态
var wmsLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("CrossSystemStatus");
OctopusCommon.Security.CrossSystemStatus.Register(builder.Configuration, wmsLogger, "WMS", "PLM", "Webhooks:PlmBaseUrl");
OctopusCommon.Security.CrossSystemStatus.Register(builder.Configuration, wmsLogger, "WMS", "OMS", "Webhooks:OmsBaseUrl");
OctopusCommon.Security.CrossSystemStatus.Register(builder.Configuration, wmsLogger, "WMS", "FIN", "Webhooks:FinBaseUrl");
app.MapGet("/health/cross-system", async (OctopusWMS.Api.Services.DataScopeService dataScope) => Results.Ok(new
{
    code = 200,
    msg = "ok",
    data = OctopusCommon.Security.CrossSystemStatus.Snapshot("WMS"),
    // V2 P3：范围只读诊断，不参与健康判定
    scope = await dataScope.GetEffectiveScopeAsync(),
})).AllowAnonymous();
app.Use(async (ctx, next) => { ctx.Request.EnableBuffering(); await next(); });
app.UseSwagger();
app.UseSwaggerUI();
app.UseCors("WmsPolicy");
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
