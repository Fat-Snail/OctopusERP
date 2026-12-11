#!/usr/bin/env bash
# ─────────────────────────────────────────────────────────────────────
# OctopusERP 提交门禁（P0 验证脚本）
#
# 用法：scripts/verify.sh [quick|full]
#   quick  （pre-push 默认）：全平台 dotnet test + 前端 npm ci + tsc
#   full   ：quick + Linux dotnet/sdk:11.0 容器复验（与 CI ubuntu 同构）
#
# 背景（2026-11-22 CI 连红复盘）：
#   1. lock 刷新删除 optional 依赖条目 → npm ci 全线失败
#      → 门禁：前端必须过 npm ci（同步性金标准）
#   2. 集成测试探测宿主机真实下游端口 → CI 容器必挂
#      → 门禁：full 模式在 Linux 容器（无宿主服务）复验
#   3. "本地绿 ≠ CI 绿"：根因是本地没跑过 CI 同款命令
#      → 门禁：钩子强制执行
# ─────────────────────────────────────────────────────────────────────
set -u

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

MODE="${1:-quick}"
FAILED=0

# ── 工具定位（兼容各种启动环境）──────────────────────────────────────
command -v dotnet >/dev/null 2>&1 || export PATH="/usr/local/share/dotnet:$PATH"
export DOTNET_ROOT="${DOTNET_ROOT:-/usr/local/share/dotnet}"
NODE22="$(ls -d "$HOME"/.nvm/versions/node/v22* 2>/dev/null | sort -V | tail -1)"
[ -n "${NODE22:-}" ] && export PATH="$NODE22/bin:$PATH"
command -v dotnet >/dev/null 2>&1 || { echo "❌ 找不到 dotnet（.NET 11 SDK）"; exit 1; }
command -v npm >/dev/null 2>&1 || { echo "❌ 找不到 npm（需 node 22，见 ~/.nvm）"; exit 1; }

# ── CI 同款清单（与 .github/workflows/ci.yml 对齐）────────────────────
BACKEND_SOLUTIONS=(
  "OctopusUMC/OctopusUMC.sln"
  "OctopusGateway/OctopusGateway.sln"
  "OctopusOA/OctopusOA.sln"
  "OctopusPLM/OctopusPLM.sln"
  "OctopusCRM/OctopusCRM.sln"
  "OctopusRetail/OctopusRetail.sln"
  "OctopusWMS/tests/OctopusWMS.Api.Tests/OctopusWMS.Api.Tests.csproj"
  "OctopusMES/tests/OctopusMES.Api.Tests/OctopusMES.Api.Tests.csproj"
  "OctopusFIN/tests/OctopusFIN.Api.Tests/OctopusFIN.Api.Tests.csproj"
  "OctopusHRM/tests/OctopusHRM.Api.Tests/OctopusHRM.Api.Tests.csproj"
  "OctopusOMS/tests/OctopusOMS.Api.Tests/OctopusOMS.Api.Tests.csproj"
)
FRONTEND_DIRS=(
  "OctopusUMC/web/OctopusUMC.Web"
  "OctopusUMC/web/OctopusUMC.H5"
  "OctopusOA/web/OctopusOA.Web"
  "OctopusOA/web/OctopusOA.H5"
  "OctopusPLM/web/OctopusPLM.Web"
  "OctopusCRM/web/OctopusCRM.Web"
  "OctopusWMS/web/OctopusWMS.Web"
  "OctopusMES/web/OctopusMES.Web"
  "OctopusRetail/web/OctopusRetail.Web"
  "OctopusPortal.Customer"
  "OctopusPortal.Supplier"
  "OctopusFIN/web/OctopusFIN.Web"
  "OctopusHRM/web/OctopusHRM.Web"
  "OctopusOMS/web/OctopusOMS.Web"
)

echo "━━━ 1/2 后端全平台测试（11 套件，失败自动重试一次容忍并行瞬态）━━━"
for sln in "${BACKEND_SOLUTIONS[@]}"; do
  echo "▶ dotnet test $sln"
  if ! dotnet test "$sln" --verbosity minimal; then
    echo "  ⚠️ 首次失败，重试一次（并行瞬态容忍，如仍失败则为真实回归）..."
    dotnet test "$sln" --verbosity minimal || { echo "  ❌ 失败：$sln"; FAILED=1; }
  fi
done

echo "━━━ 2/2 前端 npm ci + tsc（lock 同步门禁，14 项目）━━━━"
# ── 已知漂移 lock 自愈（根治「改坏 lock → 下次 pre-push 失败」循环）──────
# 背景：下列 8 个 package-lock.json 历史被错误改写，会丢失 @emnapi/core、
# @emnapi/runtime 等 optional 依赖条目，导致 npm ci 报
#   EUSAGE: Missing @emnapi/* from lock file
# 这些 lock 按项目约定永不提交（不在版本库里保留修复），因此工作区出现的任何
# 改动都是 npm install / vite build 等工具副作用，不是有效变更。
# npm ci 门禁要求以 git 中的同步版本为准，故验证前统一恢复到 HEAD 版本：
#   - 已实测 npm ci 本身不改写 lock（hash 前后一致），恢复一次即可稳定通过；
#   - 恢复仅限这 8 个约定永不提交的 lock，不触碰其他合法 lock 改动。
DRIFT_LOCKS=(
  "OctopusCRM/web/OctopusCRM.Web/package-lock.json"
  "OctopusMES/web/OctopusMES.Web/package-lock.json"
  "OctopusOA/web/OctopusOA.H5/package-lock.json"
  "OctopusOA/web/OctopusOA.Web/package-lock.json"
  "OctopusRetail/web/OctopusRetail.Web/package-lock.json"
  "OctopusUMC/web/OctopusUMC.H5/package-lock.json"
  "OctopusUMC/web/OctopusUMC.Web/package-lock.json"
  "OctopusWMS/web/OctopusWMS.Web/package-lock.json"
)
_drift=0
for lock in "${DRIFT_LOCKS[@]}"; do
  if [ -f "$lock" ] && ! git diff --quiet -- "$lock"; then
    git checkout -- "$lock"
    _drift=$((_drift + 1))
  fi
done
if [ "$_drift" -gt 0 ]; then
  echo "🔧 已自动恢复 $_drift 个已知漂移 lock（约定永不提交）至 git 版本"
fi

# ── 前置校验：git 里的 lock 本身必须含 @emnapi 条目 ─────────────────────
# 背景（2026-12-11 复盘）：自愈只把工作区恢复到 HEAD，一旦有人把漂移版本
# 提交进 git（9edf19b 就是这样），自愈会把 lock 恢复成同样缺失的版本，
# npm ci 必挂且报错绕远。这里直接检查 git 中的版本，缺失就立刻点名根因。
_bad=0
for lock in "${DRIFT_LOCKS[@]}"; do
  if git cat-file -e "HEAD:$lock" 2>/dev/null \
     && ! git show "HEAD:$lock" | grep -q '"node_modules/@emnapi/core"'; then
    echo "  ❌ git 中的 lock 缺失 @emnapi/core：$lock"
    _bad=$((_bad + 1))
  fi
done
if [ "$_bad" -gt 0 ]; then
  echo ""
  echo "❌ $_bad 个 lock 在 git 中已是漂移版本（缺 @emnapi optional 条目），npm ci 必然失败。"
  echo "   这不是工作区问题，自愈无法修复。恢复方式："
  echo "     git checkout 10eb750 -- <上面列出的 lock 路径>"
  echo "   然后单独提交这些 lock 的恢复，不要再提交漂移版本。"
  exit 1
fi
# HUSKY=0：husky 的 prepare 脚本在仓库子目录找不到 .git 会退出（CI 上靠 CI=true
# 自动跳过，本地验证须显式禁用），git hooks 已由 core.hooksPath=.githooks 统一管理
export HUSKY=0
for d in "${FRONTEND_DIRS[@]}"; do
  echo "▶ npm ci + tsc $d"
  # --prefer-offline/--no-audit/--no-fund：本地门禁只校验 lock 同步与类型，
  # 跳过审计与资助请求，避免每次 npm ci 因网络等待拖到 10 分钟以上。
  # 不用 --silent：lock 漂移时 npm ci 的错误必须能被看到，并打印具体项目名。
  if ! (cd "$d" && npm ci --prefer-offline --no-audit --no-fund && npx tsc --noEmit); then
    echo "  ❌ 失败：$d（npm ci 或 tsc，详见上方输出）"
    FAILED=1
  fi
done

# ── full：Linux 容器复验（CI ubuntu 同构，无宿主下游服务）─────────────
if [ "$MODE" = "full" ]; then
  echo "━━━ 3/3 Linux 容器复验（full 模式）━━━━━━━━━━━━━━━━━━"
  export PATH="/Applications/Docker.app/Contents/Resources/bin:$PATH"
  if ! command -v docker >/dev/null 2>&1; then
    echo "⚠️ docker 不可用，跳过 Linux 复验"
  else
    for sln in "${BACKEND_SOLUTIONS[@]}"; do
      echo "▶ [linux] dotnet test $sln"
      docker run --rm -v "$ROOT":/repo -w /repo mcr.microsoft.com/dotnet/sdk:11.0 \
        bash -c "dotnet restore '$sln' >/dev/null && dotnet test '$sln' --no-restore --verbosity minimal" || FAILED=1
    done
  fi
fi

echo "━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━"
if [ "$FAILED" -eq 0 ]; then
  echo "✅ 全部验证通过"
else
  echo "❌ 存在失败项（$FAILED 标记），禁止推送"
fi
exit $FAILED
