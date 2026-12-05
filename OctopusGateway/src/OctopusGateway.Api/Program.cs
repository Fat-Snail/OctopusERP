using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using System.Diagnostics;
using System.Reflection;
using System.Threading.RateLimiting;
using Yarp.ReverseProxy.Transforms;
using OctopusGateway.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// ── JWT 验签（UMC 签发）──────────────────────────────────────────
// 网关层只验签（保证 token 有效且来自 UMC）；audience 由各下游系统按
// 自己的 octopus-*-web 值二次校验，网关不做 audience 收敛。
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.Authority = builder.Configuration["Jwt:Authority"] ?? "http://localhost:5001";
        o.RequireHttpsMetadata = false;
        o.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
        {
            ValidateAudience = false,
            ValidateIssuer = true,
            ClockSkew = TimeSpan.FromMinutes(5),
        };
    });
builder.Services.AddAuthorization(o =>
{
    // FallbackPolicy：所有未显式匿名/授权的端点默认要求认证（含 YARP 转发的全部路由），
    // 实现"外网请求强制走网关鉴权"；/health 与 /_self/echo 以 AllowAnonymous 豁免。
    o.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

// ── 统一限流（P16：按用户固定窗口，未认证按 IP）────────────────────
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy<string>("gateway-per-user", ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.User.FindFirst("sub")?.Value
                ?? ctx.Connection.RemoteIpAddress?.ToString()
                ?? "anon",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimit:PermitLimit", 120),
                Window = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimit:WindowSeconds", 10)),
                QueueLimit = 0,
            }));
});

// ── CORS：门户前端（5184 Customer / 5185 Supplier）────────────────
builder.Services.AddCors(o => o.AddPolicy("GatewayPolicy", p =>
    p.WithOrigins("http://localhost:5184", "http://localhost:5185")
     .AllowAnyHeader()
     .AllowAnyMethod()));

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

// v1.5.5 可观测性：健康聚合 + 诊断快照（具名 HttpClient 带超时）
builder.Services.AddHttpClient("gateway-health", c => c.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddSingleton<ObservabilityService>();

// FR-12：统一审计日志（网关统一落库，追加写不可篡改）
builder.Services.AddSingleton<AuditLogService>();

// FR-13：OpenTelemetry —— Traces + Metrics，OTLP 导出。
// Aspire AppHost 会自动注入 OTEL_EXPORTER_OTLP_ENDPOINT 指向 Dashboard；
// 本地直接 dotnet run 无 endpoint 时 OtlpExporter 静默跳过，不影响启动。
var otelBuilder = builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService(
        serviceName: "octopus-gateway",
        serviceVersion: Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0"))
    .WithTracing(t =>
    {
        t.AddAspNetCoreInstrumentation(o =>
         {
             // 不记录 query string，避免 token/password 入 trace
             o.Filter = ctx => !ctx.Request.Path.StartsWithSegments("/health")
                            && !ctx.Request.Path.StartsWithSegments("/octopus");
         })
         .AddHttpClientInstrumentation()
         .AddSource("Yarp.ReverseProxy")
         .AddOtlpExporter();
    })
    .WithMetrics(m => m
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddRuntimeInstrumentation()
        .AddOtlpExporter());

var app = builder.Build();

// ── 请求访问日志 + FR-12 统一审计落库 ─────────────────────────────
app.Use(async (ctx, next) =>
{
    var sw = Stopwatch.StartNew();
    try
    {
        await next();
    }
    finally
    {
        sw.Stop();
        // 必须在 next() 之后读 user —— 认证中间件位于本中间件下游，此时 sub 已填充
        var user = ctx.User.FindFirst("sub")?.Value
            ?? ctx.Connection.RemoteIpAddress?.ToString()
            ?? "anon";
        app.Logger.LogInformation(
            "[gateway] {Method} {Path} -> {Status} {Elapsed}ms user={User}",
            ctx.Request.Method, ctx.Request.Path, ctx.Response.StatusCode,
            sw.ElapsedMilliseconds, user);

        // 只审计经网关转发的 /gw/** 请求；自身健康/诊断端点不入库。
        // 审计写入失败绝不影响主链路。
        if (ctx.Request.Path.StartsWithSegments("/gw"))
        {
            try
            {
                var audit = ctx.RequestServices.GetRequiredService<AuditLogService>();
                var operation = ctx.Request.Method switch
                {
                    "POST" => "create",
                    "PUT" or "PATCH" => "update",
                    "DELETE" => "delete",
                    _ => "read",
                };
                audit.Append(new AuditEvent(
                    EventId: 0,
                    Tenant: ctx.Request.Headers["X-Tenant-Id"].FirstOrDefault() ?? "",
                    System: AuditLogService.ExtractSystem(ctx.Request.Path),
                    UserId: user,
                    Operation: operation,
                    Method: ctx.Request.Method,
                    Path: ctx.Request.Path,
                    Params: AuditLogService.MaskParams(ctx.Request.QueryString.Value),
                    Result: ctx.Response.StatusCode.ToString(),
                    Status: ctx.Response.StatusCode >= 400 ? 0 : 1,
                    Error: null,
                    OccurredAt: DateTimeOffset.UtcNow,
                    CostMs: sw.ElapsedMilliseconds,
                    TraceId: Activity.Current?.TraceId.ToString() ?? ""));
            }
            catch (Exception ex)
            {
                app.Logger.LogWarning(ex, "[audit] 审计落库失败（不影响请求）");
            }
        }
    }
});

app.UseCors("GatewayPolicy"); // 必须指定命名策略，否则注册的白名单不生效
app.UseAuthentication();
app.UseAuthorization();
// 限流放在认证之后：per-user key 依赖已填充的 sub claim，未认证请求回落到 IP 维度
app.UseRateLimiter();

// 网关自身健康（匿名，供编排健康检查）
app.MapGet("/health", () => Results.Ok(new
{
    code = 200,
    msg = "ok",
    data = new { service = "octopus-gateway", status = "healthy", time = DateTime.UtcNow },
})).AllowAnonymous();

// 内部自检回声端点：验证"网关 → 下游"转发链路（self-route 用）
app.MapGet("/_self/echo", (HttpRequest req) => Results.Ok(new
{
    code = 200,
    msg = "echo from downstream",
    data = new
    {
        path = req.Path.Value,
        server = "octopus-gateway-self",
        time = DateTime.UtcNow,
    },
})).AllowAnonymous();

// v1.5.5 /health/full：聚合探测所有下游。全绿 200，部分降级/全挂 503，便于告警。
app.MapGet("/health/full", async (ObservabilityService svc, CancellationToken ct) =>
{
    var result = await svc.GetFullHealthAsync(ct);
    var httpStatus = result.Overall == "healthy" ? 200 : 503;
    return Results.Json(new { code = httpStatus, msg = result.Overall, data = result }, statusCode: httpStatus);
}).AllowAnonymous();

// v1.5.5 /octopus/diagnostics：运行时诊断快照（版本/环境/运行时长/路由拓扑/跨系统链路状态，无密钥）
app.MapGet("/octopus/diagnostics", async (ObservabilityService svc, CancellationToken ct) =>
{
    var snapshot = svc.GetDiagnostics();
    snapshot["crossSystem"] = await svc.GetCrossSystemDiagnosticsAsync(ct);
    return Results.Ok(new { code = 200, msg = "ok", data = snapshot });
}).AllowAnonymous();

// FR-12：跨系统审计查询（需认证，防止审计数据匿名可读）
app.MapGet("/octopus/audit", (
    AuditLogService audit,
    string? system, string? userId, string? operation, int? status,
    string? from, string? to, int pageNum = 1, int pageSize = 50) =>
{
    DateTimeOffset? fromDt = DateTimeOffset.TryParse(from, out var f) ? f : null;
    DateTimeOffset? toDt = DateTimeOffset.TryParse(to, out var t) ? t : null;
    var (rows, total) = audit.Query(new AuditQuery(system, userId, operation, status, fromDt, toDt, pageNum, pageSize));
    return Results.Ok(new { code = 200, msg = "ok", data = new { rows, total } });
}).RequireAuthorization();

// 门户 API 转发：所有 /gw/{system}/** 路由强制认证 + 统一限流
app.MapReverseProxy()
    .RequireAuthorization()
    .RequireRateLimiting("gateway-per-user");

app.Run();
