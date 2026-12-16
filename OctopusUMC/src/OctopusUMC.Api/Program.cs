using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OctopusUMC.Api.Services;
using OctopusUMC.Infrastructure.Persistence;
using Serilog;
using System.Reflection;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Serilog
builder.Host.UseSerilog((ctx, cfg) =>
    cfg.ReadFrom.Configuration(ctx.Configuration)
       .WriteTo.Console());

builder.Services.AddMemoryCache();

// 分布式缓存：Redis（生产）或内存（开发/测试）
// 配置：Redis:Connection 存在时启用 Redis；否则降级到 IDistributedCache 内存实现
var redisConn = builder.Configuration["Redis:Connection"];
if (!string.IsNullOrWhiteSpace(redisConn))
{
    builder.Services.AddStackExchangeRedisCache(o =>
    {
        o.Configuration = redisConn;
        o.InstanceName = builder.Configuration["Redis:InstanceName"] ?? "umc:";
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}

builder.Services.AddControllers(options =>
{
    options.Filters.AddService<OctopusUMC.Api.Filters.OperLogFilter>();
    options.Filters.AddService<OctopusUMC.Api.Filters.AuditLogFilter>();
});
builder.Services.AddScoped<OctopusUMC.Api.Filters.OperLogFilter>();
builder.Services.AddScoped<OctopusUMC.Api.Filters.AuditLogFilter>();
// 审计：追加写服务 + 请求级变更收集器 + EF 拦截器
builder.Services.AddScoped<OctopusUMC.Infrastructure.Persistence.AuditLogService>();
builder.Services.AddScoped<OctopusUMC.Infrastructure.Persistence.AuditChangeCollector>();
builder.Services.AddScoped<OctopusUMC.Infrastructure.Persistence.AuditSaveChangesInterceptor>();
builder.Services.AddSingleton<OctopusUMC.Api.Services.OnlineUserService>();
// JobSchedulerService 需要注入 Controller（非 Singleton 不能直接 DI），改为单例并通过 IServiceProvider 访问 Scoped 依赖
builder.Services.AddSingleton<JobSchedulerService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<JobSchedulerService>());
builder.Services.AddSignalR();
builder.Services.AddHttpContextAccessor();

// 限流策略
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;

    // 登录接口：固定窗口 — 每个 IP 每分钟最多 10 次（防暴力破解）
    options.AddFixedWindowLimiter("login", o =>
    {
        o.Window = TimeSpan.FromMinutes(1);
        o.PermitLimit = 10;
        o.QueueLimit = 0;
        o.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });

    // 全局默认：滑动窗口 — 每个 IP 每分钟 200 次
    options.AddSlidingWindowLimiter("api", o =>
    {
        o.Window = TimeSpan.FromMinutes(1);
        o.SegmentsPerWindow = 6;
        o.PermitLimit = 200;
        o.QueueLimit = 0;
    });
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "OctopusUMC API", Version = "v1", Description = "统一用户中心管理接口" });
    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath)) c.IncludeXmlComments(xmlPath);
});

// Cookie 认证（UMC 自身会话）
builder.Services.AddAuthentication("Cookies")
    .AddCookie("Cookies", options =>
    {
        options.Cookie.HttpOnly = true;
        options.Cookie.Name = "umc_session";
        options.LoginPath = "/api/account/login";
        options.Events.OnRedirectToLogin = ctx =>
        {
            // OIDC 授权请求：重定向到 UMC 前端登录页（带 returnUrl 参数）
            if (ctx.Request.Path.StartsWithSegments("/connect"))
            {
                // 原始 OIDC 授权请求完整路径
                var returnUrl = ctx.Request.Path + ctx.Request.QueryString;
                var loginUrl = $"http://localhost:5173/login?returnUrl={Uri.EscapeDataString(returnUrl)}";
                ctx.Response.Redirect(loginUrl);
                return Task.CompletedTask;
            }
            // API 请求返回 401
            ctx.Response.StatusCode = 401;
            return Task.CompletedTask;
        };
    });

builder.Services.AddAuthorization();

// CORS
builder.Services.AddCors(options =>
    options.AddPolicy("OctopusPolicy", policy =>
        policy.WithOrigins(
                "http://localhost:5173", "http://localhost:5174", "http://localhost:5175",
                "http://localhost:5176", "http://localhost:5177", "http://localhost:5178",
                "http://localhost:5179", "http://localhost:5180",
                "http://localhost:5181", "http://localhost:5182", "http://localhost:5183")
              .AllowAnyMethod()
              .AllowAnyHeader()
              .AllowCredentials()));

// EF Core：优先使用 MySQL（ConnectionStrings:DefaultConnection），无则回退 SQLite
var umcConnStr = builder.Configuration.GetConnectionString("DefaultConnection");
builder.Services.AddDbContext<ApplicationDbContext>((sp, opt) =>
{
    if (umcConnStr is not null)
        opt.UseMySQL(umcConnStr);
    else
        opt.UseSqlite($"Data Source={GetDbPath("octopus_umc.db")}");
    opt.UseOpenIddict();
    opt.AddInterceptors(sp.GetRequiredService<OctopusUMC.Infrastructure.Persistence.AuditSaveChangesInterceptor>());
});

// OpenIddict OIDC 服务端
builder.Services.AddOpenIddict()
    .AddCore(o => o.UseEntityFrameworkCore().UseDbContext<ApplicationDbContext>())
    .AddServer(o =>
    {
        o.SetAuthorizationEndpointUris("/connect/authorize")
         .SetTokenEndpointUris("/connect/token")
         .SetUserInfoEndpointUris("/connect/userinfo")
         .SetEndSessionEndpointUris("/connect/logout");

        o.AllowAuthorizationCodeFlow().RequireProofKeyForCodeExchange();
        o.AllowRefreshTokenFlow();

        o.RegisterScopes(
            OpenIddictConstants.Scopes.OpenId,
            OpenIddictConstants.Scopes.Profile,
            OpenIddictConstants.Scopes.Email,
            OpenIddictConstants.Scopes.OfflineAccess,
            "roles");

        o.AddDevelopmentEncryptionCertificate()
         .AddDevelopmentSigningCertificate();

        // 开发环境允许 HTTP（生产环境移除此行）
        o.AddEphemeralEncryptionKey()
         .AddEphemeralSigningKey();
        o.DisableAccessTokenEncryption();

        o.UseAspNetCore()
         .EnableAuthorizationEndpointPassthrough()
         .EnableTokenEndpointPassthrough()
         .EnableUserInfoEndpointPassthrough()
         .EnableEndSessionEndpointPassthrough()
         .DisableTransportSecurityRequirement(); // 开发环境允许 HTTP
    })
    .AddValidation(o =>
    {
        o.UseLocalServer();
        o.UseAspNetCore();
    });

builder.Services.AddHttpClient();
builder.Services.AddScoped<OctopusUMC.Api.Services.LogoutNotifier>();
builder.Services.AddScoped<OctopusUMC.Api.Services.UserSyncService>();
builder.Services.AddScoped<OctopusUMC.Api.Services.DeptSyncService>();
builder.Services.AddScoped<OctopusUMC.Api.Services.NoticeSyncService>();
// P9 M2: UMC → Keycloak 单向用户同步
builder.Services.AddScoped<OctopusUMC.Api.Services.KeycloakSyncService>();
// P9-补: 独立作用域同步调度器（单例，只持有 IServiceScopeFactory）
builder.Services.AddSingleton<OctopusUMC.Api.Services.KeycloakUserSyncDispatcher>();
// 部门 → Keycloak 组织组调度器（同样单例 + 独立作用域）
builder.Services.AddSingleton<OctopusUMC.Api.Services.KeycloakDeptSyncDispatcher>();
// ADR-010：客户资料（手机号/姓名）变更后回推零售域快照
builder.Services.AddScoped<OctopusUMC.Api.Services.RetailProfileSyncService>();
// 存量用户回填：仅开开关不会同步已有用户，启动后补一次全量 upsert
builder.Services.AddHostedService<OctopusUMC.Api.Services.KeycloakBackfillWorker>();
// M0: Keycloak Group 同步（组原语 + 受前缀保护的 reconcile）
builder.Services.AddScoped<OctopusUMC.Api.Services.KeycloakGroupService>();
// 菜单/权限缓存失效器（全量菜单树 + 按角色过滤的侧边栏菜单）
builder.Services.AddScoped<OctopusUMC.Api.Services.MenuCacheInvalidator>();
// 数据权限（Role.DataScope → 行级过滤）
builder.Services.AddScoped<OctopusUMC.Api.Services.DataScopeService>();
// 菜单裁剪：浏览器 my-routes 与内部菜单端点共用，避免两套口径漂移
builder.Services.AddScoped<OctopusUMC.Api.Services.MenuScopeService>();
// 字段级权限（敏感字段按 permission claim 脱敏）
builder.Services.AddSingleton<OctopusUMC.Api.Services.SensitiveFieldService>();

// SMTP 邮件服务
builder.Services.Configure<OctopusUMC.Api.Services.EmailSettings>(
    builder.Configuration.GetSection("EmailSettings"));
builder.Services.AddTransient<OctopusUMC.Api.Services.IEmailService,
    OctopusUMC.Api.Services.SmtpEmailService>();

// FR-09 短信服务：无凭证时自动进入仿真模式（与淘宝 adapter 一致策略）
builder.Services.Configure<OctopusUMC.Api.Services.SmsSettings>(
    builder.Configuration.GetSection("SmsSettings"));
builder.Services.AddSingleton<OctopusUMC.Api.Services.ISmsProvider,
    OctopusUMC.Api.Services.SimulatedSmsProvider>();
builder.Services.AddSingleton<OctopusUMC.Api.Services.ISmsProvider,
    OctopusUMC.Api.Services.CloudSmsProvider>();
builder.Services.AddScoped<OctopusUMC.Api.Services.SmsService>();

// 微信 OAuth 服务
builder.Services.Configure<OctopusUMC.Api.Services.WechatSettings>(
    builder.Configuration.GetSection("WechatSettings"));
builder.Services.AddHttpClient<OctopusUMC.Api.Services.IWechatOAuthService,
    OctopusUMC.Api.Services.WechatOAuthService>();

var app = builder.Build();

// 启动可观测：readiness 标志（DB 种子 + OpenIddict 客户端注册完成后置 true）
var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
var startupSw = System.Diagnostics.Stopwatch.StartNew();
var ready = false;

// 初始化数据库并执行种子数据
using (var scope = app.Services.CreateScope())
{
    startupLogger.LogInformation("[startup] EnsureCreated 开始");
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    db.Database.EnsureCreated();
    startupLogger.LogInformation("[startup] EnsureCreated 完成 ({Ms}ms) — 开始 Schema 自愈", startupSw.ElapsedMilliseconds);

    // ADR-007：老库补表/补列（EnsureCreated 对已存在的库不做任何增量变更）
    OctopusUMC.Infrastructure.Persistence.SchemaUpgrader.EnsureUpToDate(
        db, msg => startupLogger.LogWarning("[startup][schema] {Msg}", msg));
    startupLogger.LogInformation("[startup] Schema 自愈完成 ({Ms}ms)", startupSw.ElapsedMilliseconds);
    DbSeeder.Seed(db);
    // 每次启动推进一次菜单路由版本：菜单/角色数据可能在停机期间被外部改动，
    // 特别是修复历史 SystemCode 后，Redis 里可能仍缓存着旧的空菜单树。
    scope.ServiceProvider.GetRequiredService<OctopusUMC.Api.Services.MenuCacheInvalidator>().Invalidate();
    startupLogger.LogInformation("[startup] DbSeeder 完成 ({Ms}ms)", startupSw.ElapsedMilliseconds);

    // 存量数据订正（Seeder 只在空库插入，老库里的历史内容必须靠迁移清理）
    OctopusUMC.Infrastructure.Persistence.DataMigrationRunner.Apply(
        db, msg => startupLogger.LogWarning("[startup][migration] {Msg}", msg));

    // 种入 OpenIddict OA 客户端
    var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
    if (await manager.FindByClientIdAsync("octopus-oa-web") is null)
    {
        await manager.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = "octopus-oa-web",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            DisplayName = "OctopusOA Web",
            RedirectUris          = { new Uri("http://localhost:5174/callback") },
            PostLogoutRedirectUris = { new Uri("http://localhost:5174") },
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + "offline_access",
                OpenIddictConstants.Permissions.Prefixes.Scope + "roles",
            },
            Requirements =
            {
                OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange,
            },
        });
    }

    // 种入 OpenIddict OA H5 客户端
    if (await manager.FindByClientIdAsync("octopus-oa-h5") is null)
    {
        await manager.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = "octopus-oa-h5",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            DisplayName = "OctopusOA H5",
            RedirectUris          = { new Uri("http://localhost:5180/callback") },
            PostLogoutRedirectUris = { new Uri("http://localhost:5180") },
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + "offline_access",
                OpenIddictConstants.Permissions.Prefixes.Scope + "roles",
            },
            Requirements =
            {
                OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange,
            },
        });
    }

    // 种入 OpenIddict PLM 客户端
    if (await manager.FindByClientIdAsync("octopus-plm-web") is null)
    {
        await manager.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = "octopus-plm-web",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            DisplayName = "OctopusPLM Web",
            RedirectUris          = { new Uri("http://localhost:5175/callback") },
            PostLogoutRedirectUris = { new Uri("http://localhost:5175") },
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + "offline_access",
                OpenIddictConstants.Permissions.Prefixes.Scope + "roles",
            },
            Requirements =
            {
                OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange,
            },
        });
    }

    // 种入 OpenIddict CRM 客户端
    if (await manager.FindByClientIdAsync("octopus-crm-web") is null)
    {
        await manager.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = "octopus-crm-web",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            DisplayName = "OctopusCRM Web",
            RedirectUris          = { new Uri("http://localhost:5176/callback") },
            PostLogoutRedirectUris = { new Uri("http://localhost:5176") },
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + "offline_access",
                OpenIddictConstants.Permissions.Prefixes.Scope + "roles",
            },
            Requirements =
            {
                OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange,
            },
        });
    }

    // 种入 OpenIddict WMS 客户端
    if (await manager.FindByClientIdAsync("octopus-wms-web") is null)
    {
        await manager.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = "octopus-wms-web",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            DisplayName = "OctopusWMS Web",
            RedirectUris          = { new Uri("http://localhost:5177/callback") },
            PostLogoutRedirectUris = { new Uri("http://localhost:5177") },
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + "offline_access",
                OpenIddictConstants.Permissions.Prefixes.Scope + "roles",
            },
            Requirements =
            {
                OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange,
            },
        });
    }

    // 种入 OpenIddict MES 客户端
    if (await manager.FindByClientIdAsync("octopus-mes-web") is null)
    {
        await manager.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = "octopus-mes-web",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            DisplayName = "OctopusMES Web",
            RedirectUris          = { new Uri("http://localhost:5178/callback") },
            PostLogoutRedirectUris = { new Uri("http://localhost:5178") },
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + "offline_access",
                OpenIddictConstants.Permissions.Prefixes.Scope + "roles",
            },
            Requirements =
            {
                OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange,
            },
        });
    }

    // FR-02：FIN 财务 Web 客户端（端口 5181）
    if (await manager.FindByClientIdAsync("octopus-fin-web") is null)
    {
        await manager.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = "octopus-fin-web",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            DisplayName = "OctopusFIN Web",
            RedirectUris          = { new Uri("http://localhost:5181/callback") },
            PostLogoutRedirectUris = { new Uri("http://localhost:5181") },
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + "offline_access",
                OpenIddictConstants.Permissions.Prefixes.Scope + "roles",
            },
            Requirements = { OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange },
        });
    }

    // P16：HRM Web 客户端（端口 5182）
    if (await manager.FindByClientIdAsync("octopus-hrm-web") is null)
    {
        await manager.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = "octopus-hrm-web",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            DisplayName = "OctopusHRM Web",
            RedirectUris          = { new Uri("http://localhost:5182/callback") },
            PostLogoutRedirectUris = { new Uri("http://localhost:5182") },
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + "offline_access",
                OpenIddictConstants.Permissions.Prefixes.Scope + "roles",
            },
            Requirements = { OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange },
        });
    }

    // P16：OMS Web 客户端（端口 5183）
    if (await manager.FindByClientIdAsync("octopus-oms-web") is null)
    {
        await manager.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = "octopus-oms-web",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            DisplayName = "OctopusOMS Web",
            RedirectUris          = { new Uri("http://localhost:5183/callback") },
            PostLogoutRedirectUris = { new Uri("http://localhost:5183") },
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + "offline_access",
                OpenIddictConstants.Permissions.Prefixes.Scope + "roles",
            },
            Requirements = { OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange },
        });
    }

    // P16：客户门户（端口 5184，独立 H5/PWA）
    if (await manager.FindByClientIdAsync("octopus-customer-portal") is null)
    {
        await manager.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = "octopus-customer-portal",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            DisplayName = "Octopus 客户门户",
            RedirectUris          = { new Uri("http://localhost:5184/callback") },
            PostLogoutRedirectUris = { new Uri("http://localhost:5184") },
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + "offline_access",
                OpenIddictConstants.Permissions.Prefixes.Scope + "roles",
            },
            Requirements = { OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange },
        });
    }

    // P16：供应商门户（端口 5185）
    if (await manager.FindByClientIdAsync("octopus-supplier-portal") is null)
    {
        await manager.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = "octopus-supplier-portal",
            ClientType = OpenIddictConstants.ClientTypes.Public,
            DisplayName = "Octopus 供应商门户",
            RedirectUris          = { new Uri("http://localhost:5185/callback") },
            PostLogoutRedirectUris = { new Uri("http://localhost:5185") },
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.Endpoints.EndSession,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Scopes.Email,
                OpenIddictConstants.Permissions.Scopes.Profile,
                OpenIddictConstants.Permissions.Scopes.Roles,
                OpenIddictConstants.Permissions.Prefixes.Scope + "offline_access",
                OpenIddictConstants.Permissions.Prefixes.Scope + "roles",
            },
            Requirements = { OpenIddictConstants.Requirements.Features.ProofKeyForCodeExchange },
        });
    }
}

// 启动完成 — 标记 ready=true，子系统的 OIDC 发现请求从此刻起才能成功
ready = true;
startupSw.Stop();
startupLogger.LogInformation("[startup] UMC 已就绪 ({Ms}ms)，OIDC 发现文档可用", startupSw.ElapsedMilliseconds);

app.UseMiddleware<OctopusUMC.Api.Middleware.GlobalExceptionMiddleware>();
// 审计：模型绑定前缓冲请求体，Filter 才能记录已脱敏的入参
app.UseMiddleware<OctopusUMC.Api.Middleware.AuditBodyBufferingMiddleware>();

// 健康检查：liveness（进程活着）vs readiness（DB+OIDC 客户端就绪）
app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
app.MapGet("/health/ready", () => ready
    ? Results.Ok(new { status = "ready", elapsedMs = startupSw.ElapsedMilliseconds })
    : Results.Json(new { status = "starting", elapsedMs = startupSw.ElapsedMilliseconds }, statusCode: 503));
app.MapGet("/health", () => Results.Ok(new { status = ready ? "ready" : "starting" }));
app.UseRateLimiter();
app.UseCors("OctopusPolicy");
app.MapHub<OctopusUMC.Api.Hubs.OnlineUserHub>("/hubs/online");
app.UseSwagger();
app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "OctopusUMC v1"));
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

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
