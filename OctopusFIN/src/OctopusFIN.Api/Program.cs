using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using OctopusFIN.Api.Persistence;
using OctopusFIN.Api.Services;
using OctopusFIN.Api.Tax;
using OctopusFIN.Api.Bank;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// 分布式缓存：Redis（生产）或内存（开发/测试）
var finRedis = builder.Configuration["Redis:Connection"];
if (!string.IsNullOrWhiteSpace(finRedis))
{
    builder.Services.AddStackExchangeRedisCache(o =>
    {
        o.Configuration = finRedis;
        o.InstanceName = builder.Configuration["Redis:InstanceName"] ?? "fin:";
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

builder.Services.AddControllers(o => o.Filters.Add<OctopusFIN.Api.Filters.OperationLogFilter>())
    .AddJsonOptions(opts =>
        opts.JsonSerializerOptions.ReferenceHandler =
            System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// CORS
builder.Services.AddCors(o => o.AddPolicy("FinPolicy", p =>
    p.WithOrigins("http://localhost:5181")
     .AllowAnyHeader()
     .AllowAnyMethod()
     .AllowCredentials()));

// EF Core SQLite
builder.Services.AddDbContext<FinDbContext>(opt =>
    opt.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")
                  ?? $"Data Source={GetDbPath("octopus_fin.db")}"));

// JWT Bearer（向 UMC 验证）
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        // 保留原始 claim 名，避免 sub 被映射成 ClaimTypes.NameIdentifier 导致 FindFirst("sub") 失效。
        o.MapInboundClaims = false;
        o.Authority = builder.Configuration["Jwt:Authority"] ?? "http://localhost:5001";
        o.Audience = builder.Configuration["Jwt:Audience"] ?? "octopus-fin-web";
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

builder.Services.AddHttpClient();
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcUserService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcUserService>>(),
    "FIN"));
// MENU_UPGRADE_PLAN P2：UMC 下发菜单（失败回退本地，不锁死用户）
builder.Services.AddSingleton<OctopusCommon.Services.UmcMenuCache>();
builder.Services.AddScoped(sp => new OctopusCommon.Services.UmcMenuService(
    sp.GetRequiredService<IHttpClientFactory>(),
    builder.Configuration,
    sp.GetRequiredService<ILogger<OctopusCommon.Services.UmcMenuService>>(),
    "FIN"));

// FIN 本地 RBAC：权限解析依赖 HttpContext（读 JWT role claim）
// 注册顺序约定：具体服务 + 以基类暴露同一实例，供 OctopusCommon 的
// RequirePermissionAttribute 通过 SystemPermissionService 解析（未注册即 500 fail-closed）。
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<OctopusFIN.Api.Services.FinPermissionService>();
builder.Services.AddScoped<OctopusCommon.Security.SystemPermissionService>(sp =>
    sp.GetRequiredService<OctopusFIN.Api.Services.FinPermissionService>());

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

// Services
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<VoucherService>();
builder.Services.AddScoped<PeriodService>();
builder.Services.AddScoped<ClosingService>();
builder.Services.AddScoped<ArService>();
builder.Services.AddScoped<ApService>();
builder.Services.AddScoped<PurchaseMatchingService>();
builder.Services.AddScoped<InventoryPostingService>();
builder.Services.AddScoped<SalesRefundService>();
builder.Services.AddScoped<FixedAssetService>();
builder.Services.AddScoped<BudgetService>();
builder.Services.AddScoped<CashForecastService>();
builder.Services.AddScoped<ConsolidationService>();
builder.Services.AddScoped<AgingService>();
builder.Services.AddScoped<ReportsService>();
builder.Services.AddScoped<ProfitCenterService>();
builder.Services.AddScoped<TaxService>();
builder.Services.AddScoped<BankService>();
builder.Services.AddScoped<BiService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<PaymentMovementService>();
builder.Services.AddScoped<CostService>();

// 税务平台适配器：凭证配置齐全走金税云真实 API，否则走 Mock 确定性仿真
var taxCloudCfg = builder.Configuration["TaxCloud:MercNumber"];
if (!string.IsNullOrWhiteSpace(taxCloudCfg)
    && !string.IsNullOrWhiteSpace(builder.Configuration["TaxCloud:MerchantKey"])
    && !string.IsNullOrWhiteSpace(builder.Configuration["TaxCloud:BaseUrl"]))
{
    builder.Services.AddSingleton<ITaxAdapter, RealTaxAdapter>();
}
else
{
    builder.Services.AddSingleton<ITaxAdapter, MockTaxAdapter>();
}

// 银行直连适配器：凭证配置齐全走工行真实 API，否则走 Mock 确定性仿真
var icbcAppId = builder.Configuration["ICBC:AppId"];
if (!string.IsNullOrWhiteSpace(icbcAppId)
    && !string.IsNullOrWhiteSpace(builder.Configuration["ICBC:AppSecret"])
    && !string.IsNullOrWhiteSpace(builder.Configuration["ICBC:BaseUrl"]))
{
    builder.Services.AddSingleton<IBankAdapter, RealBankAdapter>();
}
else
{
    builder.Services.AddSingleton<IBankAdapter, MockBankAdapter>();
}

var app = builder.Build();

// DB init
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<FinDbContext>();
    db.Database.EnsureCreated();
    FinDbSeeder.Seed(db);
}

app.UseMiddleware<OctopusFIN.Api.Middleware.GlobalExceptionMiddleware>();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
// FIN 仅被动接收 webhook，无主动出站链路；端点保留空集便于网关统一聚合
app.MapGet("/health/cross-system", () => Results.Ok(new
{
    code = 200,
    msg = "ok",
    data = OctopusCommon.Security.CrossSystemStatus.Snapshot("FIN"),
})).AllowAnonymous();
app.Use(async (ctx, next) => { ctx.Request.EnableBuffering(); await next(); });
app.UseSwagger();
app.UseSwaggerUI();
app.UseCors("FinPolicy");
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
