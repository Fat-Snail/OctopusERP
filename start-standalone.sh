#!/usr/bin/env bash
# ============================================================================
# OctopusERP — standalone 一键启动（不依赖 Docker / Aspire）
#
# 与 Aspire 模式（restart.sh）的关系：
#   - Aspire 模式：Docker 起 Keycloak(8443→8088, HTTPS) + Postgres + Redis；
#   - standalone ：本地 Keycloak 发行版（Java 进程，dev-file H2 落盘）+ HTTP 8088；
#                  各业务 API 仍是 SQLite，Redis 未配置时自动降级内存缓存。
# 两种模式复用同一套端口（8088、5001-5010、5173-5186...），因此启动前会像
# restart.sh 一样自动关闭占用端口的进程：先停 Aspire 编排层与旧 standalone，
# 再 docker stop 占用端口的容器（如 Aspire 的 Keycloak，数据卷保留），最后按端口兜底强杀。
#
# 用法：
#   bash start-standalone.sh                 # 全量启动（Keycloak + API + 前端 + 可选网关/独立站）
#   bash start-standalone.sh --detach        # 后台启动，打印地址后立即返回
#   bash start-standalone.sh --keycloak-only # 仅启动 Keycloak（验证/调试用）
#   bash start-standalone.sh --backend-only  # 不启动前端 Vite
#   bash start-standalone.sh --reset-keycloak# 清空 Keycloak data（重新导入 realm）后启动
#   bash start-standalone.sh --stop          # 停止本脚本启动的所有服务
#   bash start-standalone.sh --status        # 查看各服务状态
#   bash start-standalone.sh -h
#
# 环境变量（可选）：
#   OCTOPUS_HOME         默认 ~/.octopus；Keycloak 发行版与数据落在 $OCTOPUS_HOME/keycloak
#   KEYCLOAK_VERSION     默认 26.0.0（与 Aspire 容器镜像同版本）
#   KEYCLOAK_DIST_URL    覆盖下载地址（镜像源）；默认依次尝试阿里云 Maven 镜像 / GitHub Releases
#   KEYCLOAK_PORT        默认 8088
#   KEYCLOAK_ADMIN_USER / KEYCLOAK_ADMIN_PASS 默认 admin / admin（仅本地开发）
#
# 依赖：dotnet SDK、node/npm（前端 + 私有独立站）、java 17+（Keycloak）、curl。
# 首次运行会自动下载 Keycloak 发行版（约 146MB）到 ~/.octopus/keycloak/。
# ============================================================================
set -uo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
OCTOPUS_HOME="${OCTOPUS_HOME:-$HOME/.octopus}"
KEYCLOAK_VERSION="${KEYCLOAK_VERSION:-26.0.0}"
# 显式指定下载地址时只用它；否则依次尝试阿里云 Maven 镜像（国内快）与 GitHub Releases
KEYCLOAK_DIST_URL="${KEYCLOAK_DIST_URL:-}"
KEYCLOAK_PORT="${KEYCLOAK_PORT:-8088}"
KEYCLOAK_ADMIN_USER="${KEYCLOAK_ADMIN_USER:-admin}"
KEYCLOAK_ADMIN_PASS="${KEYCLOAK_ADMIN_PASS:-admin}"

KC_ROOT="$OCTOPUS_HOME/keycloak"
KC_DIST_TGZ="$KC_ROOT/keycloak-${KEYCLOAK_VERSION}.tar.gz"
KC_HOME="$KC_ROOT/keycloak-${KEYCLOAK_VERSION}"

STATE_DIR="$ROOT/data/standalone"
PID_DIR="$STATE_DIR/pids"
LOG_DIR="$STATE_DIR/logs"
REALM_JSON="$ROOT/aspire/OctopusAspire.AppHost/keycloak/realms/octopus-realm.json"

# 本机私有扩展（独立站）：仅当存在 scripts/local.env 时才注册，与 Aspire 行为一致
if [ -f "$ROOT/scripts/local.env" ]; then
  # shellcheck disable=SC1091
  source "$ROOT/scripts/local.env"
fi

# ── 配色（非 TTY / NO_COLOR 自动降级）─────────────────────────────────────
if [ -t 1 ] && [ -z "${NO_COLOR:-}" ]; then
  C_RESET=$'\033[0m'; C_BOLD=$'\033[1m'; C_DIM=$'\033[2m'
  C_GREEN=$'\033[32m'; C_YELLOW=$'\033[33m'; C_RED=$'\033[31m'; C_CYAN=$'\033[36m'
else
  C_RESET=''; C_BOLD=''; C_DIM=''; C_GREEN=''; C_YELLOW=''; C_RED=''; C_CYAN=''
fi
step() { printf '\n%s▍ %s%s\n' "$C_BOLD$C_CYAN" "$1" "$C_RESET"; }
ok()   { printf '  %s✓%s %s\n' "$C_GREEN" "$C_RESET" "$1"; }
warn() { printf '  %s!%s %s\n' "$C_YELLOW" "$C_RESET" "$1"; }
fail() { printf '  %s✗%s %s\n' "$C_RED" "$C_RESET" "$1" >&2; }

# ── 参数 ──────────────────────────────────────────────────────────────────
MODE="all"          # all | keycloak | backend
DETACH=0
RESET_KC=0
ACTION="start"      # start | stop | status

usage() {
  awk 'NR > 1 && /^#/ { sub(/^# ?/, ""); print; next } NR > 1 { exit }' "$0"
  exit 0
}
for arg in ${1+"$@"}; do
  case "$arg" in
    --keycloak-only)  MODE="keycloak" ;;
    --backend-only)   MODE="backend" ;;
    --detach)         DETACH=1 ;;
    --reset-keycloak) RESET_KC=1 ;;
    --stop)           ACTION="stop" ;;
    --status)         ACTION="status" ;;
    -h|--help)        usage ;;
    *) printf '未知参数: %s（--help 查看用法）\n' "$arg" >&2; exit 2 ;;
  esac
done

mkdir -p "$PID_DIR" "$LOG_DIR"

# ── 通用工具 ──────────────────────────────────────────────────────────────
# 服务清单：每项 "name|port|project(csproj 相对路径)"
API_SERVICES=(
  "umc-api|5001|OctopusUMC/src/OctopusUMC.Api/OctopusUMC.Api.csproj"
  "oa-api|5002|OctopusOA/src/OctopusOA.Api/OctopusOA.Api.csproj"
  "plm-api|5003|OctopusPLM/src/OctopusPLM.Api/OctopusPLM.Api.csproj"
  "crm-api|5004|OctopusCRM/src/OctopusCRM.Api/OctopusCRM.Api.csproj"
  "wms-api|5005|OctopusWMS/src/OctopusWMS.Api/OctopusWMS.Api.csproj"
  "mes-api|5006|OctopusMES/src/OctopusMES.Api/OctopusMES.Api.csproj"
  "fin-api|5007|OctopusFIN/src/OctopusFIN.Api/OctopusFIN.Api.csproj"
  "hrm-api|5008|OctopusHRM/src/OctopusHRM.Api/OctopusHRM.Api.csproj"
  "oms-api|5009|OctopusOMS/src/OctopusOMS.Api/OctopusOMS.Api.csproj"
  "retail-api|5010|OctopusRetail/src/OctopusRetail.Api/OctopusRetail.Api.csproj"
  "gateway-api|5100|OctopusGateway/src/OctopusGateway.Api/OctopusGateway.Api.csproj"
  "miniapp-todo|5201|miniapps/todo/src/MiniappTodo.Api/MiniappTodo.Api.csproj"
)

# 前端清单："name|port|目录"
WEB_SERVICES=(
  "umc-web|5173|OctopusUMC/web/OctopusUMC.Web"
  "oa-web|5174|OctopusOA/web/OctopusOA.Web"
  "plm-web|5175|OctopusPLM/web/OctopusPLM.Web"
  "crm-web|5176|OctopusCRM/web/OctopusCRM.Web"
  "wms-web|5177|OctopusWMS/web/OctopusWMS.Web"
  "mes-web|5178|OctopusMES/web/OctopusMES.Web"
  "umc-h5|5179|OctopusUMC/web/OctopusUMC.H5"
  "oa-h5|5180|OctopusOA/web/OctopusOA.H5"
  "fin-web|5181|OctopusFIN/web/OctopusFIN.Web"
  "hrm-web|5182|OctopusHRM/web/OctopusHRM.Web"
  "oms-web|5183|OctopusOMS/web/OctopusOMS.Web"
  "retail-web|5186|OctopusRetail/web/OctopusRetail.Web"
)

ALL_PORTS=("$KEYCLOAK_PORT" 5001 5002 5003 5004 5005 5006 5007 5008 5009 5010 5100 5201 \
           5173 5174 5175 5176 5177 5178 5179 5180 5181 5182 5183 5186 5187)

pid_alive() {
  local f="$PID_DIR/$1.pid" pid
  [ -f "$f" ] || return 1
  pid=$(cat "$f" 2>/dev/null || true)
  [ -n "$pid" ] || return 1
  kill -0 "$pid" 2>/dev/null
}

port_pids() { lsof -nP -tiTCP:"$1" -sTCP:LISTEN 2>/dev/null || true; }

# HTTP 就绪探测：绕过代理环境变量，避免本机请求被 Web 代理劫持
http_ok() { curl -fsS --noproxy '*' --max-time 2 -o /dev/null "$1" 2>/dev/null; }

wait_for_http() {
  local url="$1" timeout="$2" label="$3" i=0
  while [ "$i" -lt "$timeout" ]; do
    if http_ok "$url"; then ok "$label 就绪"; return 0; fi
    i=$((i + 1))
    sleep 1
  done
  fail "$label 启动超时（${timeout}s）：$url"
  return 1
}

wait_for_port() {
  local port="$1" timeout="$2" label="$3" i=0
  while [ "$i" -lt "$timeout" ]; do
    if [ -n "$(port_pids "$port")" ]; then ok "$label 已监听 :$port"; return 0; fi
    i=$((i + 1))
    sleep 1
  done
  fail "$label 启动超时（${timeout}s）：端口 $port 未监听"
  return 1
}

# 递归终止一棵进程树（macOS 无 setsid，逐层 pgrep -P）
kill_tree() {
  local pid="$1" child
  for child in $(pgrep -P "$pid" 2>/dev/null || true); do
    kill_tree "$child"
  done
  kill -TERM "$pid" 2>/dev/null || true
}

stop_pid_file() {
  local name="$1" f="$PID_DIR/$1.pid" pid
  [ -f "$f" ] || return 0
  pid=$(cat "$f" 2>/dev/null || true)
  if [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null; then
    kill_tree "$pid"
    sleep 0.2
    kill -KILL "$pid" 2>/dev/null || true
    printf '  %s已停止%s %s (pid %s)\n' "$C_DIM" "$C_RESET" "$name" "$pid"
  fi
  rm -f "$f"
}

stop_keycloak() {
  stop_pid_file "keycloak"
}

stop_all() {
  # 先停前端/后端，最后停 Keycloak
  local entry name
  for entry in "${WEB_SERVICES[@]}"; do
    name="${entry%%|*}"; stop_pid_file "$name"
  done
  stop_pid_file "dtc-web"
  for entry in "${API_SERVICES[@]}"; do
    name="${entry%%|*}"; stop_pid_file "$name"
  done
  stop_keycloak
  ok "standalone 服务已全部停止"
}

# ── --stop / --status ─────────────────────────────────────────────────────
if [ "$ACTION" = "stop" ]; then
  step "停止 standalone 服务"
  stop_all
  exit 0
fi

if [ "$ACTION" = "status" ]; then
  step "standalone 服务状态"
  print_one() {
    local name="$1" port="$2" state="停止"
    if pid_alive "$name"; then
      state="运行中(pid $(cat "$PID_DIR/$name.pid"))"
      if [ -n "$(port_pids "$port")" ]; then state="$state · 端口:$port 监听"; else state="$state · 端口:$port 未监听"; fi
    elif [ -n "$(port_pids "$port")" ]; then
      state="未由本脚本启动 · 端口:$port 被占用"
    else
      state="停止 · 端口:$port 空闲"
    fi
    printf '  %-14s %s\n' "$name" "$state"
  }
  print_one "keycloak" "$KEYCLOAK_PORT"
  for entry in "${API_SERVICES[@]}"; do
    IFS='|' read -r name port _ <<EOF
$entry
EOF
    print_one "$name" "$port"
  done
  for entry in "${WEB_SERVICES[@]}"; do
    IFS='|' read -r name port _ <<EOF
$entry
EOF
    print_one "$name" "$port"
  done
  print_one "dtc-web" 5187
  exit 0
fi

# ── 依赖检查 ──────────────────────────────────────────────────────────────
if ! command -v dotnet >/dev/null 2>&1; then
  fail "未找到 dotnet SDK，请先安装 .NET SDK"
  exit 1
fi
if ! command -v curl >/dev/null 2>&1; then
  fail "未找到 curl"
  exit 1
fi
NODE_BIN="${OCTOPUS_NODE_BIN:-$(command -v node 2>/dev/null || true)}"
NPM_BIN="$(command -v npm 2>/dev/null || true)"
if [ "$MODE" != "keycloak" ]; then
  if [ -z "$NODE_BIN" ] || [ -z "$NPM_BIN" ]; then
    warn "未找到 node/npm：前端与私有独立站将被跳过（仅后端可启动）"
  fi
fi

# ── Keycloak：发行版准备 / realm / 主题 ────────────────────────────────────
ensure_keycloak_dist() {
  if [ -x "$KC_HOME/bin/kc.sh" ]; then return 0; fi

  step "准备 Keycloak ${KEYCLOAK_VERSION} 发行版（首次运行需下载，~146MB）"
  if ! command -v java >/dev/null 2>&1 && [ -z "${JAVA_HOME:-}" ]; then
    fail "未找到 java。Keycloak 26 需要 Java 17+，请先安装 JDK 并确保 java 在 PATH 中"
    exit 1
  fi
  mkdir -p "$KC_ROOT"
  if [ ! -s "$KC_DIST_TGZ" ]; then
    local urls=()
    if [ -n "$KEYCLOAK_DIST_URL" ]; then
      urls=("$KEYCLOAK_DIST_URL")
    else
      urls=(
        "https://maven.aliyun.com/repository/public/org/keycloak/keycloak-quarkus-dist/${KEYCLOAK_VERSION}/keycloak-quarkus-dist-${KEYCLOAK_VERSION}.tar.gz"
        "https://github.com/keycloak/keycloak/releases/download/${KEYCLOAK_VERSION}/keycloak-${KEYCLOAK_VERSION}.tar.gz"
      )
    fi
    local downloaded=0 url
    for url in "${urls[@]}"; do
      printf '  下载 %s\n' "$url"
      if curl -fL --retry 2 --retry-delay 2 --connect-timeout 20 -o "$KC_DIST_TGZ.part" "$url"; then
        downloaded=1
        break
      fi
      rm -f "$KC_DIST_TGZ.part"
      warn "该源下载失败，尝试下一个..."
    done
    if [ "$downloaded" != "1" ] || [ ! -s "$KC_DIST_TGZ.part" ]; then
      rm -f "$KC_DIST_TGZ.part"
      fail "下载 Keycloak 失败。可手动下载后放到：${KC_DIST_TGZ}（或用 KEYCLOAK_DIST_URL 指定镜像源）"
      exit 1
    fi
    mv "$KC_DIST_TGZ.part" "$KC_DIST_TGZ"
  fi
  printf '  解压到 %s\n' "$KC_ROOT"
  if ! tar -xzf "$KC_DIST_TGZ" -C "$KC_ROOT"; then
    fail "解压 Keycloak 失败：$KC_DIST_TGZ"
    exit 1
  fi
  if [ ! -f "$KC_HOME/bin/kc.sh" ]; then
    fail "解压结果不符合预期，未找到 $KC_HOME/bin/kc.sh"
    exit 1
  fi
  chmod +x "$KC_HOME/bin/"*.sh 2>/dev/null || true
  ok "Keycloak 发行版就绪：$KC_HOME"
}

sync_realm() {
  mkdir -p "$KC_HOME/data/import"
  cp "$REALM_JSON" "$KC_HOME/data/import/octopus-realm.json"
}

# 登录主题：私有扩展 OctopusDTC 提供 octopus-dtc 主题时同步过去；
# 开源用户没有该目录时创建一个继承默认 keycloak 主题的最小占位，避免 realm 里
# loginTheme=octopus-dtc 找不到主题导致登录页报错。
sync_theme() {
  local dest="$KC_HOME/themes/octopus-dtc"
  rm -rf "$dest"
  if [ -n "${OCTOPUS_DTC_DIR:-}" ] && [ -d "$OCTOPUS_DTC_DIR/keycloak-theme" ]; then
    mkdir -p "$KC_HOME/themes"
    cp -R "$OCTOPUS_DTC_DIR/keycloak-theme" "$dest"
    ok "已同步私有登录主题 octopus-dtc（来自 OctopusDTC）"
  else
    mkdir -p "$dest/login"
    printf 'parent=keycloak\nimport=common/keycloak\n' > "$dest/login/theme.properties"
    ok "未检测到私有登录主题，已生成 octopus-dtc 占位主题（继承 keycloak 默认主题）"
  fi
}

kc_running() {
  pid_alive "keycloak" && http_ok "http://127.0.0.1:${KEYCLOAK_PORT}/realms/octopus/.well-known/openid-configuration"
}

start_keycloak() {
  step "启动 Keycloak（standalone：dev-file H2，HTTP :${KEYCLOAK_PORT}）"
  if kc_running; then
    ok "Keycloak 已在运行（pid $(cat "$PID_DIR/keycloak.pid")）"
    return 0
  fi
  if [ -n "$(port_pids "$KEYCLOAK_PORT")" ]; then
    fail "端口 ${KEYCLOAK_PORT} 仍被占用（清理后未释放）："
    port_pids "$KEYCLOAK_PORT" | sed 's/^/      pid /'
    return 1
  fi

  ensure_keycloak_dist || return 1
  sync_realm
  sync_theme

  (
    cd "$KC_HOME" || exit 1
    export KC_BOOTSTRAP_ADMIN_USERNAME="$KEYCLOAK_ADMIN_USER"
    export KC_BOOTSTRAP_ADMIN_PASSWORD="$KEYCLOAK_ADMIN_PASS"
    export NO_PROXY="localhost,127.0.0.1,::1"
    export no_proxy="localhost,127.0.0.1,::1"
    exec "$KC_HOME/bin/kc.sh" start-dev \
      --http-port="$KEYCLOAK_PORT" \
      --http-host=127.0.0.1 \
      --hostname-strict=false \
      --db=dev-file \
      --import-realm
  ) >"$LOG_DIR/keycloak.log" 2>&1 &
  echo $! > "$PID_DIR/keycloak.pid"

  printf '  等待 Keycloak 就绪（首次启动需初始化数据库与导入 realm，通常 10-40s）'
  if ! wait_for_http "http://127.0.0.1:${KEYCLOAK_PORT}/realms/octopus/.well-known/openid-configuration" 150 "Keycloak"; then
    printf '\n  日志末尾（%s）：\n' "$LOG_DIR/keycloak.log"
    tail -n 20 "$LOG_DIR/keycloak.log" | sed 's/^/    /'
    return 1
  fi
  printf '  控制台: http://localhost:%s/admin  （%s / %s）\n' "$KEYCLOAK_PORT" "$KEYCLOAK_ADMIN_USER" "$KEYCLOAK_ADMIN_PASS"
}

# ── 启动前清理：与 restart.sh 一致，自动关闭占用端口的进程 ────────────────
# 顺序与 restart.sh 对齐：先停 Aspire 编排层（防止它把子进程再拉起来），
# 再停旧 standalone 进程与占用端口的 Docker 容器，最后按端口兜底强杀。
# keycloak-only 模式只处理 Keycloak 端口，不动业务端口。
target_ports() {
  local entry name port
  printf '%s\n' "$KEYCLOAK_PORT"
  if [ "$MODE" = "backend" ] || [ "$MODE" = "all" ]; then
    for entry in "${API_SERVICES[@]}"; do
      IFS='|' read -r name port _ <<EOF
$entry
EOF
      printf '%s\n' "$port"
    done
  fi
  if [ "$MODE" = "all" ]; then
    for entry in "${WEB_SERVICES[@]}"; do
      IFS='|' read -r name port _ <<EOF
$entry
EOF
      printf '%s\n' "$port"
    done
    printf '5187\n'
  fi
}

# 占用指定端口的 Docker 容器（端口映射形如 127.0.0.1:8088->8443/tcp）
docker_containers_on_port() {
  local port="$1"
  command -v docker >/dev/null 2>&1 || return 0
  docker ps --format '{{.Names}} {{.Ports}}' 2>/dev/null \
    | awk -v p=":$port->" 'index($0, p) { print $1 }' || true
}

reclaim_ports() {
  local entry name port proj asm pids c i left
  local ports=()
  for port in $(target_ports); do ports+=("$port"); done

  # 1) 本脚本上次拉起的服务（有 pid 文件就停，避免端口被自己占着）
  if [ -d "$PID_DIR" ]; then
    stop_all >/dev/null 2>&1 || true
  fi

  step "清理占用端口的进程（自动关闭，与 restart.sh 一致）"

  # 2) Aspire 编排层（非 keycloak-only）：它由 DCP 管理子进程，先杀它再杀子进程
  if [ "$MODE" != "keycloak" ]; then
    if pgrep -f "OctopusAspire.AppHost" >/dev/null 2>&1 || pgrep -f "/dcp " >/dev/null 2>&1; then
      printf '  停止 Aspire 编排层 ...\n'
      pkill -9 -f "OctopusAspire.AppHost" 2>/dev/null || true
      pkill -9 -f "\.dcp/dcp " 2>/dev/null || true
      pkill -9 -f "/dcp " 2>/dev/null || true
      sleep 2
    fi
    # 3) 残留业务进程（按程序集名清理，对应 restart.sh 的 pkill 列表）
    for entry in "${API_SERVICES[@]}"; do
      IFS='|' read -r name port proj <<EOF
$entry
EOF
      asm="$(basename "$proj" .csproj)"
      pkill -9 -f "$asm" 2>/dev/null || true
    done
  fi

  # 4) 占用端口的 Docker 容器（如 Aspire 的 Keycloak）：docker stop，保留数据卷
  for port in "${ports[@]}"; do
    for c in $(docker_containers_on_port "$port"); do
      printf '  停止占用 :%s 的容器 %s（docker stop，数据卷保留）\n' "$port" "$c"
      if [ "$MODE" = "keycloak" ]; then
        printf '    提示：若该容器来自 Aspire 编排，请同时退出 Aspire（restart.sh 终端 Ctrl+C）\n'
      fi
      docker stop "$c" >/dev/null 2>&1 || warn "容器 $c 停止失败"
    done
  done

  # 5) 按端口兜底强杀（含非本项目的监听进程，与 restart.sh 的 kill_port 一致）
  for port in "${ports[@]}"; do
    pids=$(port_pids "$port")
    if [ -n "$pids" ]; then
      printf '  关闭占用 :%s 的进程（PID %s）\n' "$port" "$(printf '%s' "$pids" | tr '\n' ' ')"
      kill -9 $pids 2>/dev/null || true
    fi
  done

  # 6) 等内核释放端口
  left=""
  i=0
  while [ "$i" -lt 8 ]; do
    left=""
    for port in "${ports[@]}"; do
      if [ -n "$(port_pids "$port")" ]; then left="$left $port"; fi
    done
    [ -z "$left" ] && break
    sleep 1
    i=$((i + 1))
  done
  if [ -n "$left" ]; then
    fail "以下端口仍被占用，无法启动：$left"
    for port in $left; do
      printf '      :%s 仍在监听（PID %s）\n' "$port" "$(port_pids "$port" | tr '\n' ' ')"
    done
    exit 1
  fi
  ok "端口已清理：${ports[*]}"
}

# ── 后端 API ──────────────────────────────────────────────────────────────
build_apis() {
  step "编译后端（首次较慢，增量后很快）"
  local entry name port proj
  for entry in "${API_SERVICES[@]}"; do
    IFS='|' read -r name port proj <<EOF
$entry
EOF
    printf '  编译 %-14s ...' "$name"
    if dotnet build "$ROOT/$proj" --nologo -v q -clp:ErrorsOnly >"$LOG_DIR/build-$name.log" 2>&1; then
      printf ' %s✓%s\n' "$C_GREEN" "$C_RESET"
    else
      printf ' %s✗%s\n' "$C_RED" "$C_RESET"
      fail "编译失败：${name}（日志 ${LOG_DIR}/build-${name}.log）"
      tail -n 20 "$LOG_DIR/build-$name.log" | sed 's/^/    /'
      exit 1
    fi
  done
}

start_api() {
  local name="$1" port="$2" proj="$3"
  if pid_alive "$name"; then
    ok "$name 已在运行"
    return 0
  fi
  (
    cd "$ROOT" || exit 1
    export ASPNETCORE_ENVIRONMENT=Development
    export ASPNETCORE_URLS="http://localhost:$port"
    export NO_PROXY="localhost,127.0.0.1,::1"
    export no_proxy="localhost,127.0.0.1,::1"
    export Keycloak__BaseUrl="http://localhost:$KEYCLOAK_PORT"
    case "$name" in
      umc-api)
        export Keycloak__SyncEnabled=true
        export InternalApi__SharedSecret="retail-internal-secret-dev"
        export Retail__BaseUrl="http://localhost:5010"
        ;;
      retail-api)
        export Keycloak__SyncEnabled=true
        export InternalApi__SharedSecret="retail-internal-secret-dev"
        ;;
    esac
    exec dotnet run --project "$ROOT/$proj" --no-launch-profile --no-build
  ) >"$LOG_DIR/$name.log" 2>&1 &
  echo $! > "$PID_DIR/$name.pid"
}

start_apis() {
  step "启动后端 API（11 个业务/网关 + miniapp-todo）"
  local entry name port proj
  for entry in "${API_SERVICES[@]}"; do
    IFS='|' read -r name port proj <<EOF
$entry
EOF
    start_api "$name" "$port" "$proj"
    printf '  已拉起 %-14s → http://localhost:%s\n' "$name" "$port"
  done

  printf '  等待各 API /health 就绪'
  local pending failed=0 deadline=0
  while [ "$deadline" -lt 180 ]; do
    pending=""
    for entry in "${API_SERVICES[@]}"; do
      IFS='|' read -r name port _ <<EOF
$entry
EOF
      if ! http_ok "http://127.0.0.1:$port/health"; then pending="$pending $name"; fi
    done
    if [ -z "$pending" ]; then printf '\n'; break; fi
    deadline=$((deadline + 1))
    sleep 1
  done
  if [ -n "$pending" ]; then
    printf '\n'
    for name in $pending; do
      if pid_alive "$name"; then
        fail "$name 仍在启动中（日志 $LOG_DIR/$name.log）"
      else
        fail "$name 进程已退出（日志 $LOG_DIR/$name.log）"
        failed=1
      fi
    done
    for name in $pending; do
      tail -n 8 "$LOG_DIR/$name.log" 2>/dev/null | sed "s/^/    [$name] /"
    done
    [ "$failed" = "1" ] && return 1
  else
    ok "全部 API 健康"
  fi
}

# ── 前端 Web ──────────────────────────────────────────────────────────────
ensure_web_deps() {
  local dir="$1" name="$2"
  if [ -d "$ROOT/$dir/node_modules" ]; then return 0; fi
  printf '  安装 %s 依赖（首次较慢）...\n' "$name"
  if [ -n "${NPM_REGISTRY:-}" ]; then
    (cd "$ROOT/$dir" && npm install --no-audit --no-fund --registry="$NPM_REGISTRY" >"$LOG_DIR/install-$name.log" 2>&1)
  else
    (cd "$ROOT/$dir" && npm install --no-audit --no-fund >"$LOG_DIR/install-$name.log" 2>&1)
  fi
}

start_webs() {
  if [ -z "$NODE_BIN" ] || [ -z "$NPM_BIN" ]; then
    warn "无 node/npm，跳前端"
    return 0
  fi
  step "启动前端 Vite（12 个）"
  local entry name port dir
  for entry in "${WEB_SERVICES[@]}"; do
    IFS='|' read -r name port dir <<EOF
$entry
EOF
    if pid_alive "$name"; then ok "$name 已在运行"; continue; fi
    ensure_web_deps "$dir" "$name" || { fail "$name 依赖安装失败（日志 $LOG_DIR/install-$name.log）"; return 1; }
    (
      cd "$ROOT/$dir" || exit 1
      export PORT="$port"
      export NO_PROXY="localhost,127.0.0.1,::1"
      export no_proxy="localhost,127.0.0.1,::1"
      # retail-web 的 OIDC authority：默认值就是 http://localhost:8088/realms/octopus；
      # 若 KEYCLOAK_PORT 被改（如测试 8089）则显式覆盖，保持与 Keycloak 一致。
      export VITE_KEYCLOAK_AUTHORITY="http://localhost:$KEYCLOAK_PORT/realms/octopus"
      exec "$NPM_BIN" run dev -- --host 127.0.0.1 --strictPort
    ) >"$LOG_DIR/$name.log" 2>&1 &
    echo $! > "$PID_DIR/$name.pid"
    printf '  已拉起 %-12s → http://localhost:%s\n' "$name" "$port"
  done

  printf '  等待前端端口监听'
  local waiting=0
  for entry in "${WEB_SERVICES[@]}"; do
    IFS='|' read -r name port _ <<EOF
$entry
EOF
    if ! wait_for_port "$port" 60 "$name"; then waiting=1; fi
  done
  [ "$waiting" = "1" ] && return 1
  return 0
}

# ── 本机私有扩展：独立站（可选）────────────────────────────────────────────
start_dtc() {
  if [ -z "${OCTOPUS_DTC_DIR:-}" ] || [ ! -f "$OCTOPUS_DTC_DIR/server/index.mjs" ]; then
    return 0
  fi
  if [ -z "$NODE_BIN" ]; then warn "无 node，跳过独立站"; return 0; fi
  step "启动本机私有扩展：独立站（:5187）"
  if pid_alive "dtc-web"; then ok "dtc-web 已在运行"; return 0; fi
  if [ -n "$(port_pids 5187)" ]; then warn "端口 5187 被占用，跳过独立站"; return 0; fi
  if [ ! -d "$OCTOPUS_DTC_DIR/node_modules" ]; then
    printf '  安装独立站依赖...\n'
    (cd "$OCTOPUS_DTC_DIR" && npm install --legacy-peer-deps --no-audit --no-fund >"$LOG_DIR/install-dtc-web.log" 2>&1) || {
      warn "独立站依赖安装失败（日志 $LOG_DIR/install-dtc-web.log），跳过"
      return 0
    }
  fi
  (
    cd "$OCTOPUS_DTC_DIR" || exit 1
    export DTC_PORT=5187
    export DTC_HOST=127.0.0.1
    export KEYCLOAK_BASE_URL="http://localhost:$KEYCLOAK_PORT"
    export NO_PROXY="localhost,127.0.0.1,::1"
    export no_proxy="localhost,127.0.0.1,::1"
    exec "$NODE_BIN" --experimental-sqlite server/index.mjs
  ) >"$LOG_DIR/dtc-web.log" 2>&1 &
  echo $! > "$PID_DIR/dtc-web.pid"
  wait_for_port 5187 60 "dtc-web" || warn "dtc-web 未就绪（日志 $LOG_DIR/dtc-web.log）"
}

# ── 汇总输出 ──────────────────────────────────────────────────────────────
print_summary() {
  printf '\n%s====== standalone 已启动 ======%s\n' "$C_BOLD$C_GREEN" "$C_RESET"
  printf '  Keycloak   http://localhost:%s  (admin / %s)\n' "$KEYCLOAK_PORT" "$KEYCLOAK_ADMIN_PASS"
  if [ "$MODE" != "keycloak" ]; then
    printf '  UMC        http://localhost:5173  (admin / Admin@123)\n'
    printf '  Retail     http://localhost:5186\n'
    if [ "$MODE" = "all" ]; then
      printf '  其他前端   OA:5174 PLM:5175 CRM:5176 WMS:5177 MES:5178 FIN:5181 HRM:5182 OMS:5183\n'
      printf '              H5: UMC 5179 / OA 5180   Gateway:5100   miniapp-todo:5201\n'
      if [ -n "${OCTOPUS_DTC_DIR:-}" ] && [ -f "$OCTOPUS_DTC_DIR/server/index.mjs" ]; then
        printf '  独立站     http://localhost:5187（本机私有扩展）\n'
      fi
    fi
  fi
  printf '  日志目录   %s\n' "$LOG_DIR"
  printf '  停止服务   bash start-standalone.sh --stop\n'
}

# ── 主流程 ────────────────────────────────────────────────────────────────
if [ "$RESET_KC" = "1" ]; then
  step "重置 Keycloak 数据（--reset-keycloak）"
  stop_keycloak
  rm -rf "$KC_HOME/data"
  ok "已清空 $KC_HOME/data（下次启动重新导入 realm）"
fi

reclaim_ports

start_keycloak || exit 1

if [ "$MODE" = "keycloak" ]; then
  print_summary
  if [ "$DETACH" = "1" ]; then exit 0; fi
  trap 'printf "\n"; bash "$0" --stop >/dev/null 2>&1 || true; exit 0' INT TERM
  printf '\n按 Ctrl+C 仅停止 Keycloak（其余服务未启动）\n'
  while :; do sleep 5; done
fi

build_apis || exit 1
start_apis || exit 1

if [ "$MODE" = "all" ]; then
  start_webs || exit 1
  start_dtc
fi

print_summary

if [ "$DETACH" = "1" ]; then
  exit 0
fi

trap 'printf "\n"; bash "$0" --stop; exit 0' INT TERM
printf '\n按 Ctrl+C 停止全部 standalone 服务\n'
while :; do sleep 5; done
