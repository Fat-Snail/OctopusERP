#pragma warning disable ASPIRERESOURCETRAITS001 // WithTags 为 Aspire 17 实验性 API
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.JavaScript;

// OctopusAspire.AppHost — 一键启动十二服务编排
// 启动顺序：后端先行，前端等待后端就绪后再起
//
// 端口规划：
//   umc-api  → http://localhost:5001  (UMC 统一用户中心，OIDC IdP)
//   oa-api   → http://localhost:5002  (OA 办公自动化)
//   plm-api  → http://localhost:5003  (PLM 商品生命周期管理)
//   crm-api  → http://localhost:5004  (CRM 客户关系管理)
//   wms-api  → http://localhost:5005  (WMS 仓储管理)
//   mes-api  → http://localhost:5006  (MES 生产与采购)
//   umc-web  → http://localhost:5173  (UMC 前端 Vite dev server)
//   oa-web   → http://localhost:5174  (OA 前端 Vite dev server)
//   plm-web  → http://localhost:5175  (PLM 前端 Vite dev server)
//   crm-web  → http://localhost:5176  (CRM 前端 Vite dev server)
//   wms-web  → http://localhost:5177  (WMS 前端 Vite dev server)
//   mes-web  → http://localhost:5178  (MES 前端 Vite dev server)
//   umc-h5   → http://localhost:5179  (UMC H5 移动端)
//   oa-h5    → http://localhost:5180  (OA H5 移动端)
//   fin-web  → http://localhost:5181  (FIN 财务前端 Vite dev server)
//   hrm-web  → http://localhost:5182  (HRM 人力前端 Vite dev server)
//   oms-web  → http://localhost:5183  (OMS 订单中台前端 Vite dev server)
//
// Aspire Dashboard → http://localhost:15256（自动打开，显示所有服务状态和日志）
//
// 数据库：各系统均使用 SQLite（无需任何外部依赖，启动时自动创建并植入种子数据）
// 切换 MySQL：在各项目 appsettings.Development.json 中添加 ConnectionStrings:DefaultConnection

var builder = DistributedApplication.CreateBuilder(args);

// 优化（基于方案 A）：
// 1. 所有后端显式 WithReplicas(1) — 防止之前多次 Restart 累积副本
// 2. 子系统后端 WaitFor(umcApi) — UMC 必须先就绪（OIDC 鉴权依赖）
// 3. Web 前端 WaitFor 各自后端 — 启动顺序确定

// ── 无 Docker 模式（OCTOPUS_NO_DOCKER=1）────────────────────────────
// Aspire DCP 只要发现 AppModel 中存在任意容器资源就会探测 Docker/Podman；
// 探测失败直接报「找到容器运行时 'docker'，但它似乎运行不正常」。
// 因此无 Docker 时必须**不注册任何容器资源**（Redis / Postgres / Keycloak 全部跳过）：
//   - Redis：不注入 Redis__Connection，各系统自动降级内存缓存
//   - Keycloak：Keycloak__BaseUrl 指向本地 standalone Keycloak（HTTP :8088，
//     用 `bash start-standalone.sh --keycloak-only` 启动）
//   - Postgres：仅 Keycloak 容器内部使用，无 Docker 模式下无消费者
var noDocker = Environment.GetEnvironmentVariable("OCTOPUS_NO_DOCKER") is "1" or "true" or "TRUE";
var localKeycloakUrl = "http://localhost:8088";

// ── Redis 分布式缓存（P1 热点缓存）────────────────────────────────
// 4 类热点：umc:menu:tree / umc:user:perms:{userId} / oa:dept:tree / plm:category:tree
// 各系统读取 Redis__Connection（未配置时降级为内存缓存，开发/测试无感）
ReferenceExpression? redisConnection = null;
if (!noDocker)
{
    var redis = builder.AddRedis("redis")
        .WithTags("基础设施");
    redisConnection = redis.Resource.ConnectionStringExpression;
}

// ── 小程序平台基础设施：Keycloak + Postgres ─────────────────────────
// 用途：小程序平台（独立域名 + 独立容器 + 不读 UMC DB）的统一 IdP
// 详情见根目录 docs/architecture/MINIAPP-PLATFORM.md
//
// 开发环境一键启动；生产环境用独立 docker-compose / k8s 部署，Aspire 不参与
// Realm 自动导入：keycloak/realms/octopus-realm.json
// 端口约定：8088（避开 .NET app 5001-5009 段）
// 管理员账号：admin / admin（仅开发；生产用 Secrets）
IResourceBuilder<PostgresServerResource>? keycloakDb = null;
IResourceBuilder<KeycloakResource>? keycloak = null;
if (!noDocker)
{
    // 固定开发密码：避免 Aspire 每次启动生成随机密码导致与持久化卷里的密码哈希不匹配
    // 生产环境用 secrets manager（参考 Aspire 文档 Parameter externalization）
    var pgPassword = builder.AddParameter("keycloak-db-password", value: "kcdev-pg-pwd-2026", secret: true);
    var kcAdminPwd = builder.AddParameter("keycloak-admin-password", value: "admin", secret: true);

    keycloakDb = builder.AddPostgres("keycloak-db", password: pgPassword)
        .WithTags("基础设施")
        // ⚠️ 必须 pin 镜像标签，原因同下面的 keycloak：
        // Aspire 13.6.1 的 AddPostgres 默认是 postgres:18.3，本机镜像缓存里没有，
        // 于是每次启动都去 Docker Hub 拉。国内网络下拉取会卡住，导致 DCP 创建容器
        // 超过 60s 超时 → AppHost 直接 SIGABRT → **keycloak / retail-api 等所有
        // WaitFor(keycloakDb) 的资源全部不启动**，表现为「端口在 LISTEN 但 curl 000」。
        // 症状排查入口：DCP 临时目录下的 keycloak-db-*_starterr_* 文件。
        // 升级这里时请先确认对应 tag 已在本地：docker images | grep postgres
        .WithImageTag("17.6")
        .WithDataVolume("octopus-keycloak-pgdata")
        .WithLifetime(ContainerLifetime.Persistent);

    keycloak = builder.AddKeycloak("keycloak", adminPassword: kcAdminPwd, port: 8088)
        .WithTags("基础设施")
        // 锁定到本机已有版本，避免每次升 Aspire SDK 都被强制拉新镜像
        // 国内 quay.io 网络不稳，pin tag 后即使 Aspire SDK 默认 tag 变了也不会去联网拉
        .WithImageTag("26.0")
        .WithDataVolume("octopus-keycloak-data")
        .WithLifetime(ContainerLifetime.Persistent)
        .WithRealmImport("./keycloak/realms")
        .WaitFor(keycloakDb);
}

// ── UMC 统一用户中心（必须先启动）──────────────────────────────
// WithReference(keycloak)：Aspire 自动注入 services__keycloak__http__0 环境变量
// 供 UMC 的 KeycloakSyncService 找到 Keycloak admin REST 端点
//
// 注意：故意不 WaitFor(keycloak)。UMC 启动不依赖 Keycloak 真正就绪
// （Keycloak 第一次启动要拉 400MB 镜像，2-5 分钟）。
// KeycloakSyncService 调用时如果 Keycloak 还没就绪会失败重试，不阻塞 UMC 启动
var umcApi = builder.AddDotnetProject("umc-api", "../../OctopusUMC/src/OctopusUMC.Api/OctopusUMC.Api.csproj")
    .WithTags("UMC")
    .WithEndpoint("http", e => e.Port = 5001)
    // 打开 UMC → Keycloak 单向同步。
    // 不开这个开关，平台员工（lisi/wangwu/editor…）在 Keycloak 里没有账号，
    // 无法登录任何 OIDC 应用；Keycloak 里只有 realm JSON 种进去的 admin/zhangsan。
    // 注意：开关只影响"后续变更"，存量用户由 KeycloakBackfillWorker 在启动后补同步。
    .WithEnvironment("Keycloak__SyncEnabled", "true")
    // ADR-010：接收零售域建号请求的内部接口密钥
    .WithEnvironment("InternalApi__SharedSecret", "retail-internal-secret-dev")
    // 客户资料变更后回推零售域快照。
    // 这里用固定端口而不用 WithReference(retailApi)：retail 已经引用了 umc，
    // 再反向引用会形成依赖环（Aspire 编排/健康检查会互相等待）。
    .WithEnvironment("Retail__BaseUrl", "http://localhost:5010")
    .WithReplicas(1);
if (redisConnection is not null) umcApi.WithEnvironment("Redis__Connection", redisConnection);
if (keycloak is not null) umcApi.WithReference(keycloak);
else umcApi.WithEnvironment("Keycloak__BaseUrl", localKeycloakUrl);

builder.AddViteApp("umc-web", "../../OctopusUMC/web/OctopusUMC.Web")
    .WithTags("UMC")
    .WithEndpoint("http", e => e.Port = 5173)
    .WithEnvironment("PORT", "5173")
    .WaitFor(umcApi);

// ── OA 办公自动化 ──────────────────────────────────────────────
var oaApi = builder.AddDotnetProject("oa-api", "../../OctopusOA/src/OctopusOA.Api/OctopusOA.Api.csproj")
    .WithTags("OA")
    .WithEndpoint("http", e => e.Port = 5002)
    .WithReplicas(1)
    .WaitFor(umcApi);
if (redisConnection is not null) oaApi.WithEnvironment("Redis__Connection", redisConnection);

builder.AddViteApp("oa-web", "../../OctopusOA/web/OctopusOA.Web")
    .WithTags("OA")
    .WithEndpoint("http", e => e.Port = 5174)
    .WithEnvironment("PORT", "5174")
    .WaitFor(oaApi);

// ── PLM 商品生命周期管理 ────────────────────────────────────────
var plmApi = builder.AddDotnetProject("plm-api", "../../OctopusPLM/src/OctopusPLM.Api/OctopusPLM.Api.csproj")
    .WithTags("PLM")
    .WithEndpoint("http", e => e.Port = 5003)
    .WithReplicas(1)
    .WaitFor(umcApi);
if (redisConnection is not null) plmApi.WithEnvironment("Redis__Connection", redisConnection);

builder.AddViteApp("plm-web", "../../OctopusPLM/web/OctopusPLM.Web")
    .WithTags("PLM")
    .WithEndpoint("http", e => e.Port = 5175)
    .WithEnvironment("PORT", "5175")
    .WaitFor(plmApi);

// ── CRM 客户关系管理 ────────────────────────────────────────────
var crmApi = builder.AddDotnetProject("crm-api", "../../OctopusCRM/src/OctopusCRM.Api/OctopusCRM.Api.csproj")
    .WithTags("CRM")
    .WithEndpoint("http", e => e.Port = 5004)
    .WithReplicas(1)
    .WaitFor(umcApi);
if (redisConnection is not null) crmApi.WithEnvironment("Redis__Connection", redisConnection);

builder.AddViteApp("crm-web", "../../OctopusCRM/web/OctopusCRM.Web")
    .WithTags("CRM")
    .WithEndpoint("http", e => e.Port = 5176)
    .WithEnvironment("PORT", "5176")
    .WaitFor(crmApi);

// ── WMS 仓储管理 ────────────────────────────────────────────────
var wmsApi = builder.AddDotnetProject("wms-api", "../../OctopusWMS/src/OctopusWMS.Api/OctopusWMS.Api.csproj")
    .WithTags("WMS")
    .WithEndpoint("http", e => e.Port = 5005)
    .WithReplicas(1)
    .WaitFor(umcApi);
if (redisConnection is not null) wmsApi.WithEnvironment("Redis__Connection", redisConnection);

builder.AddViteApp("wms-web", "../../OctopusWMS/web/OctopusWMS.Web")
    .WithTags("WMS")
    .WithEndpoint("http", e => e.Port = 5177)
    .WithEnvironment("PORT", "5177")
    .WaitFor(wmsApi);

// ── MES 生产与采购 ───────────────────────────────────────────────
var mesApi = builder.AddDotnetProject("mes-api", "../../OctopusMES/src/OctopusMES.Api/OctopusMES.Api.csproj")
    .WithTags("MES")
    .WithEndpoint("http", e => e.Port = 5006)
    .WithReplicas(1)
    .WaitFor(umcApi);
if (redisConnection is not null) mesApi.WithEnvironment("Redis__Connection", redisConnection);

builder.AddViteApp("mes-web", "../../OctopusMES/web/OctopusMES.Web")
    .WithTags("MES")
    .WithEndpoint("http", e => e.Port = 5178)
    .WithEnvironment("PORT", "5178")
    .WaitFor(mesApi);

// ── H5 移动端 ───────────────────────────────────────────────────
builder.AddViteApp("umc-h5", "../../OctopusUMC/web/OctopusUMC.H5")
    .WithTags("UMC")
    .WithEndpoint("http", e => e.Port = 5179)
    .WithEnvironment("PORT", "5179")
    .WaitFor(umcApi);

builder.AddViteApp("oa-h5", "../../OctopusOA/web/OctopusOA.H5")
    .WithTags("OA")
    .WithEndpoint("http", e => e.Port = 5180)
    .WithEnvironment("PORT", "5180")
    .WaitFor(oaApi);

// ── FIN 财务（P13）────────────────────────────────────────────────
var finApi = builder.AddDotnetProject("fin-api", "../../OctopusFIN/src/OctopusFIN.Api/OctopusFIN.Api.csproj")
    .WithTags("FIN")
    .WithEndpoint("http", e => e.Port = 5007)
    .WithReplicas(1)
    .WaitFor(umcApi);
if (redisConnection is not null) finApi.WithEnvironment("Redis__Connection", redisConnection);

builder.AddViteApp("fin-web", "../../OctopusFIN/web/OctopusFIN.Web")
    .WithTags("FIN")
    .WithEndpoint("http", e => e.Port = 5181)
    .WithEnvironment("PORT", "5181")
    .WaitFor(finApi);

// ── HRM 人力资源（P14）─────────────────────────────────────────────
var hrmApi = builder.AddDotnetProject("hrm-api", "../../OctopusHRM/src/OctopusHRM.Api/OctopusHRM.Api.csproj")
    .WithTags("HRM")
    .WithEndpoint("http", e => e.Port = 5008)
    .WithReplicas(1)
    .WaitFor(umcApi);
if (redisConnection is not null) hrmApi.WithEnvironment("Redis__Connection", redisConnection);

builder.AddViteApp("hrm-web", "../../OctopusHRM/web/OctopusHRM.Web")
    .WithTags("HRM")
    .WithEndpoint("http", e => e.Port = 5182)
    .WithEnvironment("PORT", "5182")
    .WaitFor(hrmApi);

// ── OMS 订单中台（P15）─────────────────────────────────────────────
var omsApi = builder.AddDotnetProject("oms-api", "../../OctopusOMS/src/OctopusOMS.Api/OctopusOMS.Api.csproj")
    .WithTags("OMS")
    .WithEndpoint("http", e => e.Port = 5009)
    .WithReplicas(1)
    .WaitFor(umcApi);
if (redisConnection is not null) omsApi.WithEnvironment("Redis__Connection", redisConnection);

builder.AddViteApp("oms-web", "../../OctopusOMS/web/OctopusOMS.Web")
    .WithTags("OMS")
    .WithEndpoint("http", e => e.Port = 5183)
    .WithEnvironment("PORT", "5183")
    .WaitFor(omsApi);

// ── 小程序平台 demo: miniapp-todo ─────────────────────────────────
// 端口 5201，独立容器/独立 DB，仅信任 Keycloak JWT
// 生产环境域名：todo.miniapp.octopus.com
//
// WaitFor(keycloak) 是必须的：JwtBearer + OIDC handler 启动时会拉 discovery
// 文档（/.well-known/openid-configuration）；KC 未就绪时拉取失败会被
// ConfigurationManager 缓存，导致首次登录 500（IDX20803）。
var miniappTodo = builder.AddDotnetProject("miniapp-todo", "../../miniapps/todo/src/MiniappTodo.Api/MiniappTodo.Api.csproj")
    .WithTags("小程序")
    .WithEndpoint("http", e => e.Port = 5201)
    .WithReplicas(1);
// 2026-11-19：改为等 keycloak-db。扩展 Aspire.Hosting.Keycloak 13.6.1-preview 的
// 健康检查用 http 探测 TLS management 端口（9000/https），永远 Unhealthy，
// WaitFor(keycloak) 会把下游卡死。KC 挂数据卷后 4s 启动、discovery 实测 200，
// 登录时早已就绪；discovery 刷新机制可容忍启动窗口的瞬时失败。
if (keycloak is not null) miniappTodo.WithReference(keycloak);
else miniappTodo.WithEnvironment("Keycloak__BaseUrl", localKeycloakUrl);
if (keycloakDb is not null) miniappTodo.WaitFor(keycloakDb);
_ = miniappTodo;

// ── 零售域（多租户 + 门店邀请）─────────────────────────────────────
// 端口 5010；前端 5186
//
// 与其它子系统不同：零售不使用 UMC/OpenIddict，身份完全来自 Keycloak JWT
// （docs/architecture/MINIAPP-PLATFORM.md 原则 3：不读 UMC 数据库、不调 UMC API）。
//
// WaitFor(keycloak) 是必须的，原因同 miniapp-todo：
// JwtBearer + OIDC handler 启动时拉 discovery 文档，KC 未就绪会导致首次登录 500（IDX20803）。
var retailApi = builder.AddDotnetProject("retail-api", "../../OctopusRetail/src/OctopusRetail.Api/OctopusRetail.Api.csproj")
    .WithTags("零售")
    .WithEndpoint("http", e => e.Port = 5010)
    // 开启 Keycloak Admin 调用（受控建号 + group 双写对账）。
    // 代码里默认关闭（测试环境不触网），开发编排必须显式打开，
    // 否则「邀请入店」会报「当前环境未启用 Keycloak，无法自助建号」。
    .WithEnvironment("Keycloak__SyncEnabled", "true")
    // ADR-010：零售建号改为调用 UMC 内部接口（UMC 是唯一用户主数据源）。
    // 不 WaitFor(umcApi)：建号是运行期动作，不必让零售启动被 UMC 拖慢。
    .WithReference(umcApi)
    .WithEnvironment("InternalApi__SharedSecret", "retail-internal-secret-dev")
    .WithReplicas(1);
if (redisConnection is not null) retailApi.WithEnvironment("Redis__Connection", redisConnection);
if (keycloak is not null) retailApi.WithReference(keycloak);
else retailApi.WithEnvironment("Keycloak__BaseUrl", localKeycloakUrl);
// 同 miniapp-todo：扩展健康检查探测协议不匹配，等 keycloak-db 替代
if (keycloakDb is not null) retailApi.WaitFor(keycloakDb);

builder.AddViteApp("retail-web", "../../OctopusRetail/web/OctopusRetail.Web")
    .WithTags("零售")
    .WithEndpoint("http", e => e.Port = 5186)
    .WithEnvironment("PORT", "5186")
    // 前端默认口径已改为 http（standalone 模式无 Docker）；
    // Aspire 编排下 Keycloak 容器 8088→8443(HTTPS)，这里显式覆盖回 https；
    // 无 Docker 模式连本地 standalone Keycloak，仍是 HTTP。
    .WithEnvironment("VITE_KEYCLOAK_AUTHORITY", noDocker
        ? $"{localKeycloakUrl}/realms/octopus"
        : "https://localhost:8088/realms/octopus")
    .WaitFor(retailApi);

// ── OctopusGateway 门户统一网关（P16）──────────────────────────────
// 端口 5100；/gw/{system}/** → 各子系统（YARP 转发 + UMC JWT 验签 +
// 按用户限流 + 请求日志）。路由配置见 OctopusGateway.Api/appsettings.json。
// 不 WaitFor 下游业务系统：下游未就绪时网关转发返回 502/503，不影响网关启动。
var gatewayApi = builder.AddDotnetProject("gateway-api", "../../OctopusGateway/src/OctopusGateway.Api/OctopusGateway.Api.csproj")
    .WithTags("网关")
    .WithEndpoint("http", e => e.Port = 5100)
    .WithReplicas(1)
    .WaitFor(umcApi);
if (redisConnection is not null) gatewayApi.WithEnvironment("Redis__Connection", redisConnection);
_ = gatewayApi;

// ── 可选：本机私有外部服务（如独立站）────────────────────────────────
// 私有目录与代码永不入库：仅当本机在 scripts/local.env（已 gitignore）中
// 设置 OCTOPUS_DTC_DIR 且目录存在时才注册；别人 clone 仓库后自动跳过。
// 用 AddExecutable 而非 AddViteApp，避免 Aspire 的 npm installer 在私有
// 目录里执行安装，也避免把私有路径写进开源源码。
var dtcDir = Environment.GetEnvironmentVariable("OCTOPUS_DTC_DIR");
var dtcPort = int.TryParse(Environment.GetEnvironmentVariable("OCTOPUS_DTC_PORT"), out var parsedDtcPort)
    ? parsedDtcPort : 5187;
if (!string.IsNullOrWhiteSpace(dtcDir) && Directory.Exists(dtcDir))
{
    // 私有扩展可提供自己的 Keycloak 登录/注册主题（仅按 redirect_uri 作用于该渠道）
    var dtcTheme = Path.Combine(dtcDir, "keycloak-theme");
    if (keycloak is not null && Directory.Exists(dtcTheme))
    {
        keycloak.WithBindMount(dtcTheme, "/opt/keycloak/themes/octopus-dtc", isReadOnly: true);
    }

    var dtcEntry = Path.Combine(dtcDir, "server", "index.mjs");
    var dtcNode = Environment.GetEnvironmentVariable("OCTOPUS_NODE_BIN");
    if (File.Exists(dtcEntry) && !string.IsNullOrWhiteSpace(dtcNode) && File.Exists(dtcNode))
    {
        builder.AddExecutable("dtc-web", dtcNode, dtcDir,
                "--experimental-sqlite", "server/index.mjs")
            .WithTags("私有扩展")
            .WithEnvironment("DTC_PORT", dtcPort.ToString())
            .WithHttpEndpoint(targetPort: dtcPort, port: dtcPort, isProxied: false);
    }
}

// ── 面板整洁：npm installer 置底 + 成功后自动隐藏 ─────────────────────
// Aspire 17 会为每个 AddViteApp 生成一个独立的 JavaScriptInstallerResource
// （xxx-web-installer），默认夹在各前端资源之间，启动成功后其实不再有作用。
// DisplayOrderAnnotation：数值越大越靠前，负数把它们排到默认列表最下面。
// HiddenAnnotation(OnCompletion)：安装中仍可见（失败可排查），成功后从默认列表消失。
// 需要查看隐藏资源时：Resources → 顶部滑块菜单 → Show hidden resources。
// 注意：这不改变 npm ci/install 行为，只改变资源在面板中的可见性与排序。
foreach (var installer in builder.Resources.OfType<JavaScriptInstallerResource>())
{
    installer.Annotations.Add(new DisplayOrderAnnotation(-100));
    installer.Annotations.Add(new HiddenAnnotation(HiddenBehavior.OnCompletion));
}

builder.Build().Run();
