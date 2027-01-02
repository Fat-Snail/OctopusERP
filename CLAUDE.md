# OctopusERP — Claude Code 指南

## 项目定位

| 系统 | 定位 | 角色 |
|---|---|---|
| **OctopusUMC** | 统一用户中心（身份提供商 IdP） | 认证主体，管理全平台用户、权限、组织 |
| **OctopusOA** | 办公自动化系统 | 审批流引擎，贯穿全链路（含 P17 条件分支 / 转交 / 抄送） |
| **OctopusPLM** | 商品生命周期管理 | 商品/SKU/类目/属性/审核流 |
| **OctopusCRM** | 客户关系管理 | 询盘→报价→合同→回款，客户档案管理 |
| **OctopusWMS** | 仓储管理系统 | 入库/出库/库存查询/盘点（含 P11 多货主 / 库区 / FEFO） |
| **OctopusMES** | 生产执行与采购系统 | 供应商/采购订单/工单管理（含 P12 OEE / 工序报工） |
| **OctopusFIN** | 财务系统（P13） | 复式记账 / 凭证 / AR / AP，端口 5007 |
| **OctopusHRM** | 人力资源系统（P14） | 薪酬 / KPI / 假期，端口 5008，→ FIN 自动生成薪资凭证 |
| **OctopusOMS** | 订单中台（P15） | 多渠道电商订单（淘宝/京东/拼多多/抖音/Shopify/Amazon），端口 5009 |
| **OctopusRetail** | 零售多租户 | 组织邀请 / 成员管理 / workspace 切换；**独立 Keycloak 身份域**，端口 5010 / 5186 |
| **OctopusCommon** | 共享库 | 数据迁移执行器、内部接口密钥策略（被 UMC/MES/CRM/WMS/Retail 引用） |

**核心约束**：
- 开发全程采用 **TDD（测试驱动开发）**，先写测试再写实现
- 新增页面/菜单/API 必须过**权限门禁**：读完 `.claude/rules/permission-gate.md` 并填“页面权限卡”，菜单、路由、接口、数据/租户范围缺一不可
- OA 用户退出时必须**同步注销 UMC 会话**（Back-Channel Logout）
- 生产环境标准交付：所有关键路径有集成测试覆盖

---

## 目录结构

```
/
├── OctopusUMC/
│   ├── src/
│   │   ├── OctopusUMC.Core/              # 领域层
│   │   ├── OctopusUMC.Infrastructure/    # EF Core、OpenIddict、仓储
│   │   └── OctopusUMC.Api/               # Controllers、Program.cs
│   ├── tests/
│   │   └── OctopusUMC.Api.Tests/         # API 集成测试（WebApplicationFactory）
│   └── web/OctopusUMC.Web/               # Vue 3 + Vite（UMC 管理后台）
│
├── OctopusOA/
│   ├── src/OctopusOA.Api/
│   │   ├── Persistence/                  # EF Core：Entities / OaDbContext / OaDbSeeder
│   │   ├── Services/                     # 业务服务（Scoped）
│   │   └── (db 统一存 repo_root/data/)    # 开发用 SQLite（GetDbPath() 定位）
│   ├── tests/OctopusOA.Api.Tests/
│   └── web/OctopusOA.Web/                # Vue 3 + Vite（OA 前端）
│
├── OctopusPLM/
│   ├── src/OctopusPLM.Api/
│   │   ├── Persistence/                  # EF Core：PlmDbContext / PlmDbSeeder
│   │   └── (db 统一存 repo_root/data/)
│   ├── tests/OctopusPLM.Api.Tests/       # 35 个集成测试
│   └── web/OctopusPLM.Web/              # Vue 3 + Vite + shadcn-vue + Tailwind v4
│
├── OctopusCRM/
│   ├── src/OctopusCRM.Api/
│   │   ├── Persistence/                  # EF Core：CrmDbContext / CrmDbSeeder (10张表)
│   │   └── (db 统一存 repo_root/data/)
│   ├── tests/OctopusCRM.Api.Tests/       # 38 个集成测试
│   └── web/OctopusCRM.Web/              # Vue 3 + Vite + shadcn-vue + Tailwind v4（三栏布局，与 OA/PLM 统一）
│
├── OctopusWMS/
│   ├── src/OctopusWMS.Api/
│   │   ├── Persistence/                  # EF Core：WmsDbContext / WmsDbSeeder (10张表)
│   │   └── (db 统一存 repo_root/data/)
│   ├── tests/OctopusWMS.Api.Tests/       # 41 个集成测试
│   └── web/OctopusWMS.Web/              # Vue 3 + Vite + shadcn-vue + Tailwind v4
│
├── OctopusMES/
│   ├── src/OctopusMES.Api/
│   │   ├── Persistence/                  # EF Core：MesDbContext / MesDbSeeder (6张表)
│   │   └── (db 统一存 repo_root/data/)
│   ├── tests/OctopusMES.Api.Tests/       # 117 个集成测试
│   └── web/OctopusMES.Web/              # Vue 3 + Vite + shadcn-vue + Tailwind v4
│
├── OctopusRetail/                        # 零售多租户（独立 Keycloak 身份域）
│   ├── src/OctopusRetail.Api/
│   │   ├── Controllers/                  # Invite / Member / Tenant / Workspace
│   │   ├── Services/                     # InviteService / MemberService / GroupSync*
│   │   ├── Multitenancy/                 # ITenantContext / TenantResolutionMiddleware
│   │   └── Persistence/                  # RetailDbContext（fail-closed 租户过滤器）
│   ├── tests/OctopusRetail.Api.Tests/    # 116 个集成测试
│   └── web/OctopusRetail.Web/
│
├── OctopusFIN/src/OctopusFIN.Api/        # P13 财务：12 表（科目/凭证/AR/AP/期间/银行/期初）
├── OctopusHRM/src/OctopusHRM.Api/        # P14 人力资源：7 表（员工/薪资项/薪资单/明细/假期/KPI/同步用户）
├── OctopusOMS/src/OctopusOMS.Api/        # P15 订单中台：7 表（渠道/店铺/订单/明细/SKU 映射/售后/同步用户）
├── OctopusCommon/                        # 共享库：DataMigrationRunner / InternalApiSecret
├── aspire/OctopusAspire.AppHost/         # .NET Aspire 编排（10 个后端 + 7 个前端 + Keycloak/Postgres 容器）
├── design/                               # 设计方案（零售多租户、离散制造排产）
├── docs/acceptance/                      # 验收清单
├── scripts/                              # 运维脚本（Keycloak 密码/脱敏）
├── data/                                 # 本地 SQLite（git 忽略）
├── CLAUDE.md
├── TODO.md
└── DECISIONS.md
```

---

## 技术栈

| 层次 | 技术 | 说明 |
|---|---|---|
| 后端运行时 | .NET 11 | 全部 10 个子系统 + OctopusCommon 统一 net11.0（SDK 11.0.100） |
| 编排平台 | Aspire 17.0.2 | 2026-11-22 从 13.6.1 升到 17.0.0，11-23 迁移到路径式项目模型，12-06 升到 17.0.1，2027-01-02 升到 17.0.2。Keycloak 扩展无 stable，用 `17.0.2-preview.1.26615.6`（须与主版本一致）。最低要求 .NET 10。已用 `AddDotnetProject(name, path)` 替代 `AddProject<Projects.*>`，csproj 移除全部 ProjectReference + `IsAspireProjectResource`，新增 `Aspire.Hosting.Dotnet` 包。版本由 csproj 的 `AspireVersion` / `AspireKeycloakVersion` 属性统一控制，升级只改这两处 |
| 认证框架 | OpenIddict 7.8 | OIDC/OAuth2 服务端，MIT 协议 |
| ORM | EF Core 11 + SQLite | 开发用 SQLite 文件；生产切换 MySQL（`MySql.EntityFrameworkCore` 仍为 10.0.12，见 README「版本基线与上游阻塞项」） |
| 实时通信 | SignalR | 在线用户、公告推送 |
| API 文档 | Swagger | XML 注释 + GenerateDocumentationFile |
| 日志 | Serilog | 控制台 + 文件 + 结构化 |
| 后端测试 | xUnit + WebApplicationFactory | SQLite 内存模式集成测试 |
| UMC/OA 前端 | Vue 3 + Vite + pure-admin-thin | Element Plus + UnoCSS |
| PLM 前端 | Vue 3 + Vite + shadcn-vue | Tailwind CSS v4 + TanStack Table v9 + **@lucide/vue**（已从 lucide-vue-next 迁移） |
| OIDC 客户端 | oidc-client-ts | OA.Web / PLM.Web 使用 |
| 包管理器 | npm | |

---

## 默认端口

| 服务 | 地址 | 备注 |
|---|---|---|
| OctopusUMC.Api | http://localhost:5001 | Aspire 固定端口 |
| OctopusUMC.Web | http://localhost:5173 | Vite dev server |
| OctopusOA.Api | http://localhost:5002 | Aspire 固定端口 |
| OctopusOA.Web | http://localhost:5174 | Vite dev server |
| OctopusPLM.Api | http://localhost:5003 | |
| OctopusPLM.Web | http://localhost:5175 | |
| OctopusCRM.Api | http://localhost:5004 | JWT Bearer 向 UMC 验证 |
| OctopusCRM.Web | http://localhost:5176 | OIDC client_id: octopus-crm-web |
| OctopusWMS.Api | http://localhost:5005 | JWT Bearer 向 UMC 验证 |
| OctopusWMS.Web | http://localhost:5177 | OIDC client_id: octopus-wms-web |
| OctopusMES.Api | http://localhost:5006 | JWT Bearer 向 UMC 验证 |
| OctopusMES.Web | http://localhost:5178 | OIDC client_id: octopus-mes-web |
| OctopusUMC.H5 | http://localhost:5179 | Cookie 认证，移动端入口枢纽（P5）|
| OctopusOA.H5 | http://localhost:5180 | OIDC client_id: octopus-oa-h5，全功能 OA 移动端（P5）|
| OctopusFIN.Api | http://localhost:5007 | P13 财务，JWT Bearer 向 UMC 验证 |
| OctopusHRM.Api | http://localhost:5008 | P14 人力资源，OIDC client_id: octopus-hrm-web |
| OctopusOMS.Api | http://localhost:5009 | P15 订单中台，OIDC client_id: octopus-oms-web |
| OctopusRetail.Api | http://localhost:5010 | 零售域（多租户 + 门店邀请），Keycloak client_id: octopus-retail |
| OctopusRetail.Web | http://localhost:5186 | 零售域前端，workspace 切换 + 邀请管理 |
| Customer Portal | http://localhost:5184 | P16 客户门户，OIDC client_id: octopus-customer-portal |
| Supplier Portal | http://localhost:5185 | P16 供应商门户，OIDC client_id: octopus-supplier-portal |
| Keycloak | **https://localhost:8088**（Aspire）/ **http://localhost:8088**（standalone） | 小程序平台 + 零售域 IdP，realm: octopus，admin/admin。⚠️ Aspire 把 8088 映射到容器 **8443(HTTPS)**，用 `http://` 连不上（curl 返回 000）；standalone 无 Docker 模式是本地 Java 进程跑 **HTTP** 8088 |
| Aspire Dashboard | http://localhost:15256 | 服务监控 + 日志聚合 |

> 通过 Aspire 启动时用 HTTP，由 `ASPIRE_ALLOW_UNSECURED_TRANSPORT=true` 允许。
>
> ⚠️ 零售域与其它子系统不同：它**不使用 UMC/OpenIddict**，身份完全来自 Keycloak JWT
> （`MINIAPP-PLATFORM.md` 原则 3）。改动 `octopus-realm.json` 后必须
> `bash restart.sh --reset-kc` 重建 realm，否则新 client / mapper / groups 不会生效。

---

## 一键启动（.NET Aspire）

```bash
cd aspire/OctopusAspire.AppHost
dotnet run
# Dashboard: http://localhost:15256
```

**无 Docker 的 standalone 模式**：`bash start-standalone.sh`（根目录）。本地 Keycloak 发行版（`~/.octopus/keycloak/keycloak-26.0.0`，dev-file H2，HTTP 8088，非 Docker）+ 各 API/前端；支持 `--detach/--keycloak-only/--backend-only/--reset-keycloak/--status/--stop`。两种模式端口相同；启动前会自动清理占用端口的进程（与 `restart.sh` 一致：停 Aspire 编排与旧 standalone、`docker stop` 占用端口的容器、按端口兜底强杀），切换模式直接运行即可。backend 的 Keycloak 基址解析统一为 `services:keycloak:https:0 → services:keycloak:http:0 → Keycloak:BaseUrl → http://localhost:8088`（Aspire 注入 https 优先；standalone 无注入走 http）。

**关键配置要点（AppHost.csproj）**：
- `TargetFramework`：`net11.0`（历史备注：早期 net10.0 有过 DCP TLS 兼容问题，现已可用）
- 项目注册用 `builder.AddDotnetProject("name", "../../相对路径/App.csproj")`（Aspire 17 路径式模型，**不用** ProjectReference + `IsAspireProjectResource`）
- `AddDotnetProject` 后用 `.WithEndpoint("http", e => e.Port = N)` 覆盖端口（不能再调 `WithHttpEndpoint`）
- `AddViteApp(name, path)`（Aspire 13.x/17.x，不是 `AddNpmApp`）
- **Aspire 17 升级 (2026-11-22)**：所有 Aspire 包统一 `17.0.0`，Keycloak 扩展 `17.0.0-preview.1.26567.5`（无 stable）。全量 `dotnet build` 0 错误，NuGet 漏洞警告 NU1903/1904 随之消失。
- **Aspire 17.0.1 补丁 (2026-12-06)**：AppHost 所有 Aspire 家族包升到 `17.0.1`，Keycloak 扩展升到 `17.0.1-preview.1.26602.2`。csproj 新增 `AspireVersion` / `AspireKeycloakVersion` 两个属性集中管理版本，避免多处漂移。本机与 Linux 容器（dotnet/sdk:11.0）均 `dotnet build` 0 错误 0 警告；`dotnet list package` 确认全家族主版本一致。
- **路径式项目模型迁移 (2026-11-23)**：`AddProject<Projects.X>("name")` → `AddDotnetProject("name", "../../相对路径/App.csproj")`，12 处全部迁移；csproj 删除全部 ProjectReference + `IsAspireProjectResource`，新增 `Aspire.Hosting.Dotnet` 17.0.0 包。`WithReference`/`WaitFor`/`WithEndpoint`/`WithReplicas` 链式配置原样保留、完全兼容。clean rebuild 0 警告 0 错误。不再生成 `Projects.*` 生成类型。回滚：用 `/tmp/*bak-pathmigration-20261123-070515` 覆盖 Program.cs + csproj 后 restore

**launchSettings.json 必须设置**：
- `HTTPS_PROXY=""` / `HTTP_PROXY=""`：清空代理，防 DCP TLS EOF
- `PATH` 含 `/usr/local/bin`：确保 node/npm 可找到

**常见 Aspire 问题**：

| 问题 | 解决 |
|---|---|
| `Projects.OctopusUMC_Api` 找不到 | ProjectReference 缺少 `IsAspireProjectResource` |
| `http endpoint already exists` | 用 `.WithEndpoint("http", e => e.Port = N)` 而非 `WithHttpEndpoint` |
| DCP TLS EOF | launchSettings.json 设 `HTTPS_PROXY=""` |
| 端口被占用 | `kill $(lsof -ti:20228 -ti:15256)` |
| **控制台刷满 `Authorization failed … DenyAnonymousAuthorizationRequirement` + `WatchInteractions - 401`** | **不是故障，是仪表盘标签页过期**。Aspire dashboard 的**登录令牌每次重启都会轮换**（实测两次重启的 `?t=` 不同），而浏览器里没关掉的旧标签页仍持旧令牌，其 `WatchInteractions` gRPC 长连接被判未认证 → 每秒重连 → 刷屏。**处理**：用本次启动打印的 `Login URL`（`http://localhost:15256/login?t=…`）刷新标签页，或直接关掉它。**根治（已配置）**：`aspire/OctopusAspire.AppHost/appsettings.json` 把 `Microsoft.AspNetCore.Authorization` / `.Hosting.Diagnostics` / `.Routing` / `.Server.Kestrel` 压到 `Warning`——实测日志从 933 行/125 条 401 降到 44 行/0 条。注意 JSON **不能写注释**，把说明塞进 `Logging:LogLevel` 的伪注释键会被当成"日志级别"校验而直接崩 |
| **Aspire 报「找不到容器运行时 'docker'，但它似乎运行不正常」/「容器运行时不正常」** | **不是没装 Docker，是 Docker Desktop 的引擎没在跑**。典型状态：Docker Desktop 进程在、`~/.docker/run/docker.sock` 文件也在（残留），但 `docker info` 报 `Cannot connect to the Docker daemon`。常见诱因是 Docker Desktop 的**资源保护模式（Resource Saver）**在空闲时停掉了 Linux 虚拟机。处理：打开 Docker Desktop 点 Start 恢复引擎；长期避免则 Settings → Resources 关闭 Resource Saver。**校验：`docker version --format '{{.Server.Version}}'` 必须输出非空版本号**，输出为空即引擎未就绪，此时重启 Aspire 没有意义 |
| **AppHost 启动即崩（SIGABRT / exit 134），日志有 `Polly.Timeout.TimeoutRejectedException: ... allowed timeout of '00:01:00'`，且 `docker ps -a` 里看不到 keycloak 容器** | DCP 创建容器对象超时。根因通常是持久化资源每次都被重建：csproj 缺 `<UserSecretsId>` → Aspire 无法持久化自动分配的公网端口（日志会有 `Failed to persist public port ... for proxyless endpoint`）→ 端口每次都变 → 容器重建 → Keycloak 冷启动超过 60s。**修法**：在 `OctopusAspire.AppHost.csproj` 的 `PropertyGroup` 中加 `<UserSecretsId>octopus-aspire-apphost</UserSecretsId>`，重启一次后端口即被记住 |
| **代码访问 Keycloak 报 `HttpIOException: The response ended prematurely (ResponseEnded)`** | 把**明文 HTTP 打到了 HTTPS 端口**。Aspire 的 `AddKeycloak(port: 8088)` 映射的是容器 8443(HTTPS)，所以基址必须是 `https://localhost:8088`。任何读 `services:keycloak:http:0` 的地方都会取到 `http://`，因此**优先读 `services:keycloak:https:0`**（见 `KeycloakAdminClient.BaseUrl` / `KeycloakSyncService.BaseUrl`）。附带：dev 自签证书，浏览器首次访问需手动信任。standalone 模式（`start-standalone.sh`）是本地 Keycloak HTTP 8088，无 Aspire 注入，代码回退 `Keycloak:BaseUrl=http://localhost:8088`，不会触发该问题 |
| **`restart.sh` 跑完后 Docker 引擎变成不可用** | 旧版 `restart.sh` 的端口清理列表里含 **8088**。8088 是 Keycloak 容器发布的端口（`127.0.0.1:8088->8443`），监听者是 Docker Desktop 的端口转发进程——kill 掉它会把 Docker 打坏，随后 Aspire 报「找到容器运行时 'docker'，但它似乎运行不正常」。**已修：不要把 8088 放进 kill 列表**，Keycloak 容器由 DCP 管理 |
| **Docker Desktop 在跑但 `docker info` 报 Cannot connect** | 引擎未启动或被「残留进程」卡住。查 `~/Library/Containers/com.docker.docker/Data/log/host/com.docker.backend.log`，若见 `Lingering processes detected` 就彻底结束所有 `Docker.app` 进程后重启。校验：`docker version --format '{{.Server.Version}}'` 非空 |
| 某资源端口在 LISTEN 但 `curl` 返回 000 | 是 DCP 代理在监听、上游进程还没起。**不要据此判断服务正常**；用 `pgrep -f "OctopusXXX.Api"` 确认后端进程真实存在 |
| **`docker ps -a \| grep keycloak` 查不到容器，:8088 不监听，且依赖它的资源（retail-api 等）也不启动** | 先看 DCP 临时目录里的启动错误：`find /var/folders/*/T/aspire-dcp* -name "*_starterr_*" -size +0 -exec cat {} \;`。**最常见是镜像没 pin**：Aspire 的 `AddPostgres` 默认 `postgres:18.3`、`AddKeycloak` 默认 tag 会随 SDK 版本变；本机镜像缓存没有时就去 Docker Hub 拉，国内网络下卡住 → DCP 创建容器超过 60s 超时 → AppHost SIGABRT → 所有 `WaitFor(keycloakDb)` 的资源全部不启动。**修法**：给容器资源显式 `.WithImageTag("<本机已有版本>")`（`docker images` 确认），参考 `keycloak-db` 的 `postgres:17.6` 与 `keycloak` 的 `26.0` |

---

## 架构原则

### 整洁架构（后端）

```
依赖方向（严格单向）：Api → Infrastructure → Core
```

- **Core**：零外部依赖，含实体、接口、用例、领域事件
- **Infrastructure**：实现 Core 接口，含 DbContext、仓储、OpenIddict
- **Api**：HTTP 编排层，Controller ≤ 10 行，只调用 UseCase

### TypeScript 严格要求

- `strict: true`，禁 `any`，禁 `@ts-ignore`
- 前端类型必须与后端 C# DTO 一一镜像（camelCase 字段名、类型、可选性）
- 类型定义集中放 `src/api/{模块}/types.ts`
- 全局通用类型（`ApiResponse<T>`、`PagedResult<T>`）放 `src/api/types.ts`
- 详细规则见 `.claude/rules/code-style.md`

### TDD 流程

```
1. 写失败的测试（Red）
2. 写最小实现让测试通过（Green）
3. 重构代码，测试保持通过（Refactor）
```

### 权限门禁（新增页面 / 菜单 / API 必须执行）

> 完整规则、页面权限卡、审查红线见 `.claude/rules/permission-gate.md`。
> 适用范围：新增或修改页路由、菜单、列表/详情/统计/导出、写接口、AI 工具调用、角色授权。
> **漏菜单授权、漏后端权限、漏数据/租户范围 = 任务未完成。** 不能只做前端隐藏。

开工前先在回复/PR 中填“页面权限卡”：系统、路由、UMC 菜单 path、页面查看权限码、
操作权限码、逐角色授权、租户字段、数据范围、读接口、写接口、必加测试。
角色/租户不明确时先问用户，**禁止默认全员可见或只给 admin**。

- **UMC**：`BusinessMenuSeeder` 登记 C 菜单 + F 按钮，C 菜单 `Permission` 填页面权限码；
  存量库必须幂等增量补齐。`DbSeeder` 按角色逐项白名单授权（禁止 `SystemCode == "xxx"` 全量）；
  旧角色越界授权要一起移除，不能只加不减。
- **前端**：每条 route 必须有 `meta.perm`；侧边栏以 UMC `source==='umc'` 为准，
  UMC 空菜单绝不回退全量；`localGroups` 每项都带 `perm` 并 fail-closed。
- **后端**：新读接口和新写接口都必须 `[RequirePermission]`，不能只靠 `[Authorize]`；
  `PermissionSource=union`，权限码常量/角色映射与 UMC 菜单保持一致。
- **数据/租户**：列表、详情、统计、导出、自动补全、写前归属、后台任务都要过滤；
  租户只能从服务端身份上下文取，不能信 query/body；新表带租户字段；
  `yiyi_admin` 不是全局 `admin`，UMC 范围失败 fail-closed。
- **测试**：必须覆盖未登录 401、无权限角色 403、有权限 200、`my-menus` 差集、
  直接 URL 拦截、**读接口 403**、跨租户同 ID 列表/详情/写操作隔离、参数篡改与范围失败。

出现以下任一情况直接阻断：业务接口只有 `[Authorize]`、路由无 `meta.perm`、
本地兜底菜单无 perm、按整个 systemCode 批量授权、用 `yiyi_admin` 当全量管理员、
用前端传的 `tenantId`/`createdBy` 决定范围、只过滤列表不做详情/统计/导出。

---

## OctopusUMC 功能清单

### 阶段一：核心框架（已完成）

| 模块 | 功能描述 |
|---|---|
| **OIDC 身份提供商** | 授权码流 + PKCE、客户端凭据流、刷新令牌流 |
| **用户认证** | 注册、登录（Cookie 会话）、登出 |
| **SSO** | 为 OA 等外部系统提供 SSO，支持 Back-Channel Logout |

### 阶段二：权限体系（已完成；UMC 现有 166 个测试，含用户主数据与密码安全）

| 模块 | 功能描述 |
|---|---|
| **RBAC** | 菜单/按钮权限 + 五种数据权限范围 |
| **用户管理** | CRUD + 绑定角色/部门/职位 + 启用禁用/重置密码 |
| **机构/职位/菜单/角色/字典** | 完整 CRUD |
| **多公司兼职** | UserDept.IsPrimary 区分主/兼职部门，支持跨公司查询 |

### 种子用户（admin/Admin@123）

| UserId | UserName | 公司 | 状态 |
|---|---|---|---|
| 1 | admin | 章鱼科技 | 启用 |
| 2 | zhangsan | 章鱼科技(主)/海星科技(兼) | 启用 |
| 3 | lisi | 章鱼科技 | 启用 |
| 4 | wangwu | 章鱼科技 | **禁用** |
| 5 | editor | 章鱼科技 | 启用 |
| 6 | zhaoliu | 海星科技 | 启用 |

> 种子变更：删除 `data/octopus_umc.db` 后重启（所有 db 文件统一在 repo root 的 `data/` 目录）

### 阶段三：扩展功能（待开发）

访问日志、操作日志、在线用户（SignalR）、公告管理、文件管理、任务调度（Sundial）、服务监控、系统配置、导入导出（Magicodes.IE）、限流（AspNetCoreRateLimit）

---

## OctopusOA 功能清单

> 完整 API 清单、审批流设计、职员管理、各功能详细数据表见 `.claude/rules/oa-features.md`

### 数据持久化（SQLite via EF Core，已完成）

```
OctopusOA.Api/Persistence/
├── Entities.cs       20 个实体类
├── OaDbContext.cs    DbSet + Fluent 配置 + List<string>→JSON ValueConverter
└── OaDbSeeder.cs     幂等 Seed（仅在 SyncUsers 为空时插入）
```

**数据库**：开发用 `data/octopus_oa.db`（`GetDbPath()` 定位 repo root）；测试用 `Data Source=:memory:;Cache=Shared`

**关键表**（20 个，`oa_*` 前缀）：
```
用户/部门：  oa_sync_user, oa_dept, oa_user_dept
审批：       oa_workflow_template, oa_workflow_node, oa_approval, oa_approval_record
职员：       oa_employee, oa_employee_education/_work/_family/_emergency
公告：       oa_notice, oa_notice_read
考勤：       oa_attendance_rule, oa_user_shift, oa_attendance, oa_attendance_fix
会议室：     oa_meeting_room, oa_meeting_booking
```

**关键设计**：
- 所有 Service 是 **Scoped**，跟随 OaDbContext
- `oa_attendance` 对 `(UmcUserId, Date)` 建唯一索引
- JSON 列：`oa_sync_user.OaRoles` 用 `ValueConverter<List<string>, string>`
- 补卡联动：`ApprovalService.Approve()` 在 `template.TemplateCode == "attendance_fix"` 时，通过 `IServiceProvider.GetRequiredService<AttendanceService>()` 调用 `HandleApprovalFix(approval)`
- 审批 SLA：`WorkflowNode.SlaHours` → `Approval.CurrentNodeDeadline`，`ApprovalSlaWorker`（BackgroundService）每 30 分钟扫描并设 `IsOverdue=true`
- SignalR：`NotificationHub`（`/hubs/notification`）+ `NotificationService` 推送审批结果/公告；`POST /api/internal/notify` 接收跨系统通知（HMAC 可选）
- 限流：固定窗口 100 次/分钟，`MapControllers().RequireRateLimiting("api")`
- 操作日志：`[OperationLog("...")]` + `OperationLogFilter` 过滤器，Serilog 结构化输出
- Webhook 链路：OA 审批通过/驳回 → CRM `/api/approval-callback`（HMAC `X-Crm-Signature`）

### OA 角色

| OA 角色 | oaRole | 权限范围 |
|---------|--------|----------|
| OA 管理员 | oa_admin | 全部菜单 + 流程模板管理 |
| 普通员工 | oa_user | 首页 + 我的工作 + 个人中心 |
| 部门主管 | oa_manager | oa_user + 本部门审批 |

### OA 功能模块（已完成）

| 模块 | 状态 |
|---|---|
| SSO 登录 / Back-Channel Logout | ✅ |
| 用户同步（HMAC-SHA256 Webhook） | ✅ |
| 可定制审批流（leave / expense / attendance_fix） | ✅ |
| 职员管理（入职 H5 流程） | ✅ |
| 通讯录（部门树 + 用户卡片） | ✅ |
| 公告通知（含已读状态） | ✅ |
| 考勤打卡（多班次 + 日历） | ✅ |
| 会议室预订（冲突检测） | ✅ |
| 待办中心（聚合首页） | ✅ |
| 审批 SLA 超期检测（BackgroundService） | ✅ |
| SignalR 实时通知（bell badge 实时更新） | ✅ |
| 跨系统 Webhook 链路（OA→CRM→WMS，MES→WMS→CRM） | ✅ |
| 限流（100 次/分钟/IP，固定窗口） | ✅ |
| 操作日志（`[OperationLog]` AOP） | ✅ |

### OA 全局技术约定

**统一 HTTP 工厂** `src/utils/http.ts`：
- `createAuthedHttp(baseURL)` — 带 JWT + 自动时间格式化
- `createPublicHttp(baseURL)` — 无 JWT（H5 用）
- 响应拦截器：字段名以 `Time`/`At`/`Date` 结尾的 ISO UTC 字符串自动转北京时间

**弹出层组件（Dialog / Sheet / Select）**：
- OA.Web 中为**自定义实现**，不使用 shadcn-vue 安装版本（reka-ui 模块级单例状态会在约 15 次 SPA 导航后冻结 UI）
- 实现：`provide/inject` + `<Teleport to="body">` + `v-if`
- 组件位置：`src/components/ui/dialog/`、`sheet/`、`select/`

**测试用户隔离**：`TestAuthHandler` 支持 `X-Test-UserId` header 切换测试用户

---

## OctopusPLM 功能清单

### 后端（已完成，35 个测试）

- **商品状态机**：`draft → pending_review → approved → active → discontinued`（+ `rejected`）
- **类目树**：多级树形，含属性模板（SPU属性 / SKU维度）
- **属性库**：全局属性，含枚举值管理
- **SKU 矩阵**：按维度属性自动生成 SKU 组合
- **审核流**：提交/审核通过/驳回/上架/下架 + 审核历史记录
- **统计接口**：`/api/product/stats` 按状态统计商品数

### 前端（已完成）

- **UI 栈**：shadcn-vue + Tailwind CSS v4 + TanStack Table v9 + @lucide/vue
- **商品列表**：状态栏筛选 + 关键词搜索 + 列设置 + 分页 + 点击行跳转详情
- **商品详情**：基本信息 + 类目模版版本信息（版本号/创建人/发布人/生效时间）+ 属性 + SKU + 审核历史时间线
- **商品新增/编辑**：原生 `<select>` 类目选择（扁平化缩进）+ 动态属性 + SKU 矩阵 + 审核历史时间线
- **类目管理**：左树 CRUD + 右侧属性库 CRUD

---

## OctopusCRM 功能清单

### 后端（已完成，38 个集成测试）

- **客户管理**：客户 CRUD + 联系人管理 + 关键词搜索
- **询盘管理**：询盘创建/分配/关闭，关联客户
- **报价管理**：报价单 CRUD + 明细 + 提交审批（HMAC 回调） + 确认流程
- **合同管理**：从确认报价创建合同 + 提交审批 + 激活/发货/完成/终止状态机
- **回款管理**：添加回款 + 确认 + 提交审批（金额≥ 10 万需审批）
- **统计接口**：`/api/stats/summary` 汇总客户数/询盘数/合同数/合同金额

**数据库**：开发用 `data/octopus_crm.db`（`GetDbPath()` 定位 repo root）；测试用 `Data Source=:memory:;Cache=Shared`

**HMAC 签名验证**：`X-Crm-Signature: sha256=<HMAC-SHA256(rawBody, crm-shared-secret-dev)>`，Controller 读原始请求体（`EnableBuffering()`）避免序列化差异

**Webhook 链路**（P6 跨系统事件链）：
- `POST /api/approval-callback`：接收 OA 审批结果（HMAC `X-Crm-Signature`）；若通过，`ContractService` 触发 WMS 库存预占
- `POST /api/webhook/ship-confirm`：接收 WMS 出库发货通知，更新合同状态为 shipped
- 发出：合同激活 → WMS `/api/webhook/reserve-stock`（HMAC `X-Wms-Signature`）
- 共享秘钥：`CrmSync:SharedSecret = crm-shared-secret-dev`；`Webhooks:WmsSecret = wms-shared-secret-dev`
- 限流：100 次/分钟；操作日志：`[OperationLog]` 标记写操作（创建合同/提交审批/发货/完成/终止/添加回款）

### 前端（已完成）

**UI 架构**（与 OA/PLM 统一三栏布局）：

```
src/components/app/
├── AppShell.vue    # 三栏容器（ModuleRail + SubMenu + TopBar + slot）
├── ModuleRail.vue  # 56px 模块导航栏（UMC/OA/PLM/CRM 互跳）
├── SubMenu.vue     # 200px 二级菜单（工作台/客户/询盘/报价/合同）
├── TopBar.vue      # 顶栏（面包屑 + 搜索 + 通知铃 + 用户头像/登出）
└── PageHeader.vue  # 页面标题组件

src/components/ui/
└── avatar.vue      # 头像组件

src/lib/
└── utils.ts        # cn() 工具函数
```

- **工作台**：4 张统计卡（客户数/询盘数/合同数/合同金额）+ 快捷入口；PageHeader 组件 + `p-5` 内容区
- **客户管理**：关键词搜索 + 等级/状态筛选 + 列设置 + 分页 + 新建对话框
- **询盘/报价/合同**：关键词搜索 + 状态筛选 + 列设置 + 分页（操作按钮含 stopPropagation）
- **ModuleRail 互通**：OA/PLM 侧边栏已启用 CRM 跳转入口（`:5176`）

**Badge 颜色规范**（与 OA/PLM 一致，禁止写死 Tailwind 颜色）：
- 活跃/成功/通过：`bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]`
- 警告/进行中：`bg-[color-mix(in_oklch,var(--warning)_18%,transparent)] text-[var(--warning)]`
- 信息/待处理：`bg-[color-mix(in_oklch,var(--info)_14%,transparent)] text-[var(--info)]`
- 危险/拒绝：`bg-[color-mix(in_oklch,var(--danger)_14%,transparent)] text-[var(--danger)]`
- 主色（A 级/已发货）：`bg-primary-soft text-[var(--primary-soft-fg)]`
- 中性/停用：`bg-muted text-muted-foreground`

**跨系统种子数据关联**（`CrmDbSeeder.cs`）：

| CRM 数据 | 关联系统 | 关联字段 | 示例 |
|---|---|---|---|
| 询盘/报价/合同 明细 | PLM | `PlmProductId` | iPhone 15 Pro (PLM ProductId=1), 小米 14 (PLM ProductId=2) |
| 报价/合同 | OA | `OaApprovalId` | OA 审批 Id=1,2 |
| 询盘负责人/创建人 | UMC | `AssignedTo`/`CreatedBy` | zhangsan (UmcUserId=2), lisi (UmcUserId=3) |

种子客户（5 个）：示例客户1(A级) / 示例客户2(B级) / 示例客户3(C级) / 示例客户4(A级，链接 PLM) / 示例客户5(B级，链接 PLM)

---

## OctopusWMS 功能清单

### 后端（已完成，41 个集成测试）

- **仓库管理**：仓库 CRUD + 自动生成 WH-XXXXXX 编码 + 启/停用
- **库存管理**：库存查询（按仓库/关键词分页）+ 摘要统计 + 低库存预警 + 手动调整
- **入库管理**：入库单 CRUD（IN-yyyyMMdd-XXXX 编码）+ 收货确认（自动更新库存）
- **出库管理**：出库单 CRUD（OUT-yyyyMMdd-XXXX 编码）+ 发货确认（自动扣减库存）
- **盘点管理**：盘点任务（按现有库存生成条目）+ 提交盘点结果
- **统计接口**：`/api/stats/summary`（仓库数/今日入库/待出库/低库存预警/总库存条目）

**数据库**：开发用 `data/octopus_wms.db`（`GetDbPath()` 定位 repo root）；测试用 `Data Source=:memory:;Cache=Shared`

**关键表**（10 个，`wms_` 前缀）：
```
用户：         wms_sync_user
仓库：         wms_warehouse, wms_location
库存：         wms_inventory（唯一索引 WarehouseId+PlmProductId）
入库：         wms_inbound_order, wms_inbound_item
出库：         wms_outbound_order, wms_outbound_item
盘点：         wms_stocktake, wms_stocktake_item
```

**跨系统种子数据关联**（`WmsDbSeeder.cs`）：

| WMS 数据 | 关联系统 | 示例 |
|---|---|---|
| 出库单 | CRM | `CrmContractId=1,2` |
| 入库单 | MES | `MesPurchaseOrderId=1,2` |
| 库存/入出库明细 | PLM | `PlmProductId=1,2` |

**Webhook 链路**（P6 跨系统事件链）：
- `POST /api/webhook/reserve-stock`：接收 CRM 合同激活，锁定库存（`LockedQuantity +=`）；签名：`X-Wms-Signature`
- `POST /api/webhook/receive-goods`：接收 MES 完工，自动创建入库单并更新库存；签名：`X-Wms-Signature`
- 发出：出库发货 → CRM `/api/webhook/ship-confirm`（`X-Crm-Signature`）
- 共享秘钥：`WmsSync:SharedSecret = wms-shared-secret-dev`；`Webhooks:CrmSecret = crm-shared-secret-dev`
- 限流：100 次/分钟；操作日志：`[OperationLog]` 标记创建出库单/出库发货

---

## OctopusMES 功能清单

### 后端（已完成，117 个集成测试）

- **供应商管理**：供应商 CRUD + 自动生成 SUP-XXXXXX 编码 + A/B/C 等级
- **采购订单**：采购单 CRUD（PO-yyyyMMdd-XXXX 编码）+ 提交审批 + 批准/驳回 + 金额自动汇总
- **工单管理**：工单 CRUD（WO-yyyyMMdd-XXXX 编码）+ 开工/完工 + 工序进度更新
- **统计接口**：`/api/stats/summary`（供应商数/进行中采购/进行中工单/已完成工单/采购总金额）

**数据库**：开发用 `data/octopus_mes.db`（`GetDbPath()` 定位 repo root）；测试用 `Data Source=:memory:;Cache=Shared`

**关键表**（6 个，`mes_` 前缀）：
```
用户：         mes_sync_user
采购：         mes_supplier, mes_purchase_order, mes_purchase_item
生产：         mes_work_order, mes_work_order_process
```

**跨系统种子数据关联**（`MesDbSeeder.cs`）：

| MES 数据 | 关联系统 | 示例 |
|---|---|---|
| 采购订单 | OA | `OaApprovalId=3` |
| 采购订单 | WMS | `WmsInboundOrderId=1,2` |
| 工单/采购明细 | PLM | `PlmProductId=1,2` |

**Webhook 链路**（P6 跨系统事件链）：
- 发出：工单完工 → WMS `/api/webhook/receive-goods`（`X-Wms-Signature`）
- 共享秘钥：`Webhooks:WmsSecret = wms-shared-secret-dev`
- 限流：100 次/分钟；操作日志：`[OperationLog]` 标记开工/完工

---

## 开发流程（六步闸门制）

> 完整 Step 细节、通过标准、验证命令见 `.claude/rules/dev-workflow.md`

```
Step 1 前端样板  →  Step 2 后端骨架  →  Step 3 接口确认
                                              ↓
Step 6 功能验收  ←  Step 5 SSO打通  ←  Step 4 前后端联调
```

**当前状态（按实际运行统计）**：

| 子系统 | 测试数 |
|---|---:|
| UMC | 166 |
| Retail | 116 |
| MES | 120 |
| OA | 131 |
| WMS | 42 |
| CRM | 38 |
| PLM | 35 |
| FIN | 19 |
| HRM | 11 |
| OMS | 10 |
| **合计** | **688** |

前端 7 个（UMC / OA / PLM / CRM / WMS / MES / Retail），全部通过
`npx tsc --noEmit` + `npm run build`；CI 覆盖 10 个后端 + 7 个前端。

P6–P9 功能已全部实装：跨系统 Webhook 链路、审批 SLA + 超期检测、限流 + 操作日志（P8）、SignalR 统一通知中心（P9）。

---

## TDD 规范

```csharp
// 命名：被测方法_场景_预期结果
[Fact]
public async Task RegisterUser_WithDuplicateEmail_Returns409Conflict() { }

[Fact]
public async Task Login_WithCorrectCredentials_SetsCookieAndReturns200() { }
```

**禁止 Mock 数据库**：集成测试连真实 SQLite（`Data Source=:memory:;Cache=Shared`）。

**关键路径必测**：

| 场景 | 类型 |
|---|---|
| 注册 → 登录 → 获取用户信息 | API 集成测试 |
| OIDC 授权码流完整握手 | API 集成测试 |
| Back-Channel Logout 同步注销 | API 集成测试 |
| 无权限用户访问受保护接口 | API 集成测试 |

---

## 编码规范

1. **Controller 轻量**：方法体 ≤ 10 行，只调用 UseCase
2. **统一响应**：`{ "code": 200, "msg": "操作成功", "data": {...} }`
3. **密码安全**：`BCrypt.HashPassword`，work factor ≥ 12
4. **Cookie 安全**：`HttpOnly = true`，`Secure = true`（生产必须）
5. **PKCE 强制**：所有浏览器端 Public Client 必须使用 PKCE
6. **CORS 白名单**：禁止 `AllowAnyOrigin` + `AllowCredentials` 组合
7. **迁移手动执行**：生产环境禁止启动时自动迁移
8. **前端 HTTP 工具函数** `unwrap<T>()`：
   ```typescript
   function unwrap<T>(res: AxiosResponse<ApiResponse<T>>): T {
     if (res.data.code !== 200) throw new Error(res.data.msg || '请求失败')
     return res.data.data
   }
   // 401 拦截器：跳过 /account/me 探测请求，防死循环
   const isSessionProbe = url.includes('/account/me')
   if (!alreadyOnLogin && !isSessionProbe) window.location.href = '/login'
   ```

---

## 常见坑点速查

| 问题 | 原因 | 解决 |
|---|---|---|
| CORS 预检 401 | `UseCors` 在 `UseAuthentication` 之后 | 调整中间件顺序 |
| OIDC discovery 404 | UMC.Api 不可从浏览器访问 | 确认 UMC 地址浏览器可达 |
| Token audience 不匹配 | OA `Audience` ≠ UMC `client_id` | 两端必须完全一致 |
| redirect_uri_mismatch | URL 末尾斜杠/大小写不一致 | 精确匹配，包括协议和端口 |
| Back-Channel Logout 未触发 | OpenIddict 未注册 logout endpoint | 确认权限中包含 `Endpoints.Logout` |
| EF 迁移找不到 DbContext | 缺少 `IDesignTimeDbContextFactory` | 在 Infrastructure 中实现工厂类 |
| 登录弹窗成功但 `/me` 仍 401 | 后端返回 HTTP 200 + `{"code":401}` 业务码 | `http.ts` 中用 `unwrap()` 检查 `code !== 200` |
| 登录页 `/account/me` 死循环 | 401 拦截器无条件跳 `/login` | 跳转前判断 `url.includes('/account/me')` 则跳过 |
| SQLite 种子数据未更新 | 旧 `.db` 文件预先存在不会重建 | 删除 `data/octopus_*.db` 后重启 API |
| EF Core LINQ 常量捕获错误 | 在 `.Select()` 内使用 Dictionary | 先 `.ToListAsync()` 再内存 `.Select()` |
| C# Guid 格式切片错误 | `$"SKU-{Guid.NewGuid():N[..6]}"` 语法错误 | 改为 `Guid.NewGuid().ToString("N")[..6]` |
| SPA 导航后 UI 冻结 | reka-ui Dialog/Sheet/Select 模块级单例 | 使用 OA.Web 自定义组件（`src/components/ui/`） |
| Aspire DCP TLS EOF | 机器有 `HTTPS_PROXY` | launchSettings.json 设 `HTTPS_PROXY=""` |
| CRM API 端口占用（5004） | `appsettings.json` 的 `"Urls"` 字段与 DCP 代理冲突 | 删除 `appsettings.json` 中的 `"Urls"` 字段，端口由 Aspire 控制 |
| CRM 登录无反应（CORS） | UMC CORS 白名单缺少 `:5176` | `Program.cs` 的 `WithOrigins` 加入 `http://localhost:5176` |
| CRM/PLM API 一律 401 | OpenIddict access token 不含 audience，`ValidateAudience = true` 导致拒绝 | `TokenValidationParameters` 中设 `ValidateAudience = false`（PLM 同理） |
| 前端列表接口 404 | `createAuthedHttp('/api/xxx')` 后追加 `/list`，后端根路由无此路径 | 列表用 `http.get('')`，无需 `/list` 后缀 |
| 列表行 @click 不触发 | `<td>` 上 `@click.stop` 拦截了冒泡，行点击事件到达不了 `<tr>` | `<td>` 去掉 `@click.stop`，改为在各操作按钮 `onClick` 内加 `e.stopPropagation()` |
| SQLite db 文件找不到 | 各 API 相对路径因启动方式不同（Aspire/dotnet run/IDE）而变化 | `Program.cs` 末尾用 `GetDbPath()` 向上遍历目录寻找 `CLAUDE.md` 定位 repo root，db 统一存 `data/` |
| SignalR 连接 403 | OA CORS 只允许 `:5174` | OA `Program.cs` `WithOrigins` 已扩展为所有子系统前端（5173-5178） |
| SignalR token 无效 | WebSocket 不支持 Authorization header | OA `AddJwtBearer` 已配置 `OnMessageReceived` 从 query string `access_token` 取值 |
| Webhook 接收方 Body 为空 | 中间件在 controller 读前已消费 Body | WMS/CRM 已在 `Program.cs` 中用 `EnableBuffering()` 中间件；OA 新增了同样的中间件 |
| 启动崩溃 `no such column` / `has no column named` | 实体新增字段后 `EnsureCreated` 不会增量补列 | DbSeeder 第一行调用 `EnsureSchemaUpToDate(db)`：模型驱动遍历 `db.Model.GetEntityTypes()`，缺列就 `ALTER TABLE ADD COLUMN`。已在 OA/PLM/MES 实装，新表用 `GenerateCreateScript + IF NOT EXISTS` 兜底 |
| 启动崩溃 `no such table` | 新增表后旧 db 不会自动建 | 同上，`GenerateCreateScript()` 重放 CREATE TABLE 时注入 `IF NOT EXISTS` |
| **`git add` 报 "paths are ignored" 但 `git check-ignore` 说没忽略** | 全局 `~/.gitignore_global` 里有规则（本机是裸 `data`），会匹配任意层级同名目录 | `git add -f`，并建议把全局规则改锚定形式（`/data/`） |
| **CI 报 `TS2307 Cannot find module './build/plugins'` / `'@/views/contract/…'` 但本地正常** | `.gitignore` 里裸 `build/`、`contract/` 会命中前端**源码目录**，导致文件从未被提交（或同步时被 `git add -A` 跳过） | 规则锚定成 `/build/`、`/contract/`；已跟踪但被忽略的文件要 `git add -f` |
| **CI 前端 `npx tsc --noEmit` 永远通过（假绿）** | 根 `tsconfig.json` 是 `{ "files": [], "references": [...] }`，裸 `tsc` 一个文件都不编译 | 根配置改为 `extends: ./tsconfig.app.json` **并显式写 `include`**（extends 不继承 include），另需 `src/shims-vue.d.ts` |
| **本地改完 tsconfig 突然大量 `TS2307 ./App.vue`** | `node_modules/.tmp/*.tsbuildinfo` 陈旧 | `rm -rf node_modules/.tmp` 后重跑；CI 是干净环境不受影响 |
| **数据迁移"跑了但什么都没改"** | 用 `ExecuteSqlRaw` 执行脚本：EF 会无条件 `string.Format`，注释里的 `{Foo}` 抛 `FormatException` 且被 catch 吞掉 | 共享库 `OctopusCommon.Persistence.DataMigrationRunner` 已改用原始 ADO；测试传 `throwOnError: true` |
| **内部接口 403，提示"服务端未配置内部接口密钥"** | 密钥策略 fail-closed：非 Development/Test 且未配置 `InternalApi:SharedSecret` 时拒绝 | 编排里注入该配置；本地/测试环境自动回退开发密钥 |
| **Aspire 里 keycloak/keycloak-db 显示「未知」，retail-web 报 `Failed to fetch`** | Docker Desktop 未运行，`docker.sock` 不存在，DCP 建不出容器 | `open -a Docker` 启动引擎，确认镜像 `keycloak:26.0`/`postgres:17.6` 在本地，再重启 Aspire；排查入口是 DCP 临时目录的 `*_starterr_*` |
| **curl 能取到 discovery JSON，但浏览器仍 `Failed to fetch`** | 长期运行的 Chrome 进程缓存了陈旧的证书信任判定，`fetch()` 不重新校验（地址栏导航会） | 完全退出浏览器（Cmd+Q）后重开；自查命令用 `curl -sk`（自签证书需 `-k`） |
| **Keycloak demo 证书过期导致 HTTPS 全挂** | `keycloak:26.0` 内置自签证书 `CN=localhost`，`notAfter` 固定（当前为 2026-11-20 08:40 UTC），每台机器相同 | 到期前更换正式证书或重新签发；`openssl s_client -connect localhost:8088 \| openssl x509 -noout -dates` 查有效期 |
| **网关 5100 端口 LISTEN 但请求全部超时（000）** | 新增的 `OctopusGateway.Api` 缺 `Properties/launchSettings.json` → Aspire/DCP 未注入 Development 环境和动态端口，应用回落到默认 `5000` + Production 模式，而 DCP 代理转发到分配的动态端口（如 27419），两边对不上 → `connection refused`。**其余服务都有该文件所以正常** | 补 `Properties/launchSettings.json`（`ASPNETCORE_ENVIRONMENT=Development` + applicationUrl），与其他服务一致；重建+重启后网关监听动态端口、5100 恢复。自查：`grep -rh 'Now listening' <DCP目录>/*_out`，若网关是 5000 而其他是 124xx/27xxx 即为此问题 |
| **`restart.sh` 后 Dashboard（:15256）打不开，看着像全栈启动失败** | `~/.aspire/dashboard/runs`、`~/.docker/buildx/activity` 带 `com.apple.provenance` 扩展属性受 macOS TCC 保护；从工具沙箱启动的 `dotnet run` 无权写入 → Dashboard SQLite `disk I/O error`、buildx `operation not permitted`。**实际 11 个后端 + 前端全部健康**（`/health` 200），只是 Dashboard 挂了 | **手动在终端跑 `./restart.sh`**（有 TCC 授权）即可；若目录已损坏，`mv ~/.aspire/dashboard/runs ~/.aspire/dashboard/runs.bak-$(date +%Y%m%d-%H%M%S)`（buildx activity 同理）后重启让其重建。**判断服务死活用 `curl :5001/health`，别用 Dashboard 打不开做判断** |
| **服务隔一会儿突然全停，所有端口 000** | 用 AI 工具/后台任务跑 `restart.sh`，会话轮次结束时系统发 SIGKILL（exit 137），连带把整个 DCP 进程树一起杀掉 | **必须在自己的终端前台跑 `./restart.sh`**，终端进程不受工具会话清理影响，稳定常驻。不要用工具后台任务长期托管 Aspire |
| **Dashboard 里 keycloak 显示 `Running (Unhealthy)`，但登录/下游都正常** | Aspire.Hosting.Keycloak 13.6.1-preview 扩展默认注册对"管理端点 /health/ready"的健康检查，但容器以 dev/HTTP 模式跑（8088→8080、管理口 9000），扩展的 HTTPS 端点订阅（`SubscribeHttpsEndpointsUpdate`）与实际端口不匹配 → 探不通 → Unhealthy。**服务本身完全正常** | 先实测证伪：`curl -s http://localhost:8088/realms/octopus/.well-known/openid-configuration` 应 200；管理口 `curl -s http://localhost:10450/health/ready`（端口看 `docker port`）应返回 `{"status":"UP"}`。**若两者都 200 即为误报，可忽略**。真实依赖已用 `WaitFor(keycloakDb)` 规避。不要贸然覆盖健康检查——有 issue 报告改法会导致 BeforeStartEvent 重复端点崩溃（aspire#16979） |

---

## 列表页规范（全平台统一模板）

所有业务列表页（PLM/CRM/WMS/MES）遵循以下模式：

### 结构
```
<PageHeader title="..." :sub="`共 ${total} 条...`">
  <template #actions>  [新建按钮]  </template>
</PageHeader>

<div class="p-5 space-y-3">
  <!-- 1. 筛选栏 -->
  <div class="bg-card border border-border rounded-... px-3 py-2.5 flex items-center gap-2 flex-wrap">
    [关键词搜索框 w-[200px] 带 Search 图标]
    [状态/等级/类型 <select> 各一个]
    [搜索按钮] [重置按钮（带 X 图标）]
    <div class="relative ml-auto" data-col-picker>  [列设置按钮 + 下拉面板]  </div>
  </div>

  <!-- 2. 表格 -->
  <div class="bg-card border border-border rounded-...">
    [TanStack Table]
  </div>

  <!-- 3. 分页 -->
  <div class="flex items-center justify-end ...">
    [上一页] [N / M] [下一页]
  </div>
</div>
```

### 列可见性（localStorage 持久化）
```typescript
const STORAGE_KEY = '{system}-{entity}-list-cols-v1'   // 如 'crm-customer-list-cols-v1'
const ALL_COL_DEFS: ColDef[] = [
  { key: 'xxx', label: '标签', defaultOn: true/false },
]
function loadColVis(): VisibilityState { /* localStorage → JSON.parse → fallback default */ }
const colVisibility = ref<VisibilityState>(loadColVis())

// 必须在主键列和操作列设置 enableHiding: false
// 在 useVueTable 中绑定:
state: { get columnVisibility() { return colVisibility.value } }
```

### 行点击导航
- 列表行 `@click` → `router.push('/xxx/detail/${row.original.id}')`
- 操作按钮的 `onClick` 必须带 `e.stopPropagation()` 防止触发行跳转
- `<td>` 不要加 `@click.stop`（会阻断行事件冒泡到 `<tr>`）

### 筛选逻辑
```typescript
function search() { pageNum.value = 1; loadData() }
function reset() { keyword.value = ''; statusFilter.value = ''; pageNum.value = 1; loadData() }
// select 的 @change="search"，input 的 @keyup.enter="search"
// API 调用：undefined 替代空字符串（避免传 "" 给后端）
keyword: keyword.value || undefined
```

### 分页
```typescript
const totalPages = computed(() => Math.ceil(total.value / pageSize))
// pageSize 固定 20，pageNum 前端维护
```

---

## 与 Claude 协作方式

提问时注明系统 + 模块 + 具体任务：

```
"OctopusPLM：给商品列表页加批量删除功能（TDD）"
"OctopusOA：补卡审批联动考勤更新逻辑"
"OctopusUMC，Phase 5：集成 SignalR 在线用户模块"
```

**补充参考文档**：
- `.claude/rules/oa-features.md` — OA 功能详细规格 + 完整 API 清单
- `.claude/rules/dev-workflow.md` — 六步闸门制完整细节 + Gate 通过标准
- `.claude/rules/implementation-plan.md` — 分阶段实施计划（Phase 0-5）
- `.claude/rules/ui-spec.md` — shadcn-vue 迁移规范（PLM/OA 前端）
- `.claude/rules/code-style.md` — TypeScript + C# 编码风格规范
- `.claude/rules/testing.md` — 测试规范
- `.claude/rules/api-conventions.md` — API 约定 + OpenIddict 配置
- `.claude/rules/permission-gate.md` — 新增页面/菜单/API 的权限门禁、页面权限卡与审查红线
