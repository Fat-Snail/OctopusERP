<script setup lang="ts">
import { ref, computed, onMounted, onUnmounted } from 'vue'
import { Download, Cpu, CheckCircle, XCircle, Loader2, RefreshCw, AlertTriangle, Circle } from '@lucide/vue'
import ButtonVue from '@/components/ui/button.vue'
import BadgeVue from '@/components/ui/badge.vue'

import { usePlmPermsStore } from '@/store/modules/plmPerms'
import { oidcService } from '@/services/oidcService'

// 写操作按钮与后端命名策略同源隐藏（策略表见 PlmPolicies.Rules）。
const perms = usePlmPermsStore()

interface ModelStatus {
  state: 'idle' | 'downloading' | 'done' | 'error'
  phase?: 'checking' | 'downloading' | 'verifying' | 'loading' | 'ready' | 'error'
  progressPct: number
  downloadedMb: number
  totalMb: number
  modelLoaded: boolean
  modelPath?: string
  cached?: boolean
  source?: string | null
  error: string | null
}

type StepState = 'done' | 'active' | 'pending' | 'error'

const status = ref<ModelStatus | null>(null)
const loadError = ref<string | null>(null)
const actionError = ref<string | null>(null)
const notice = ref<string | null>(null)
const loading = ref(false)
let pollTimer: number | null = null

function authHeaders(): Record<string, string> {
  const token = oidcService.getAccessToken()
  return token ? { Authorization: `Bearer ${token}` } : {}
}

async function fetchStatus() {
  try {
    const res = await fetch('/api/vector/model/status', { headers: authHeaders() })
    if (!res.ok) throw new Error(`HTTP ${res.status}`)
    status.value = await res.json() as ModelStatus
    loadError.value = null
  } catch (e) {
    status.value = null
    const msg = e instanceof Error ? e.message : '未知错误'
    loadError.value = msg.includes('403')
      ? '当前账号没有模型管理权限（需要 admin 或 yiyi_admin）。请切换管理员账号后重试。'
      : `获取模型状态失败：${msg}`
  }
}

function stopPolling() {
  if (pollTimer !== null) {
    window.clearInterval(pollTimer)
    pollTimer = null
  }
}

function startPolling() {
  stopPolling()
  pollTimer = window.setInterval(async () => {
    await fetchStatus()
    const s = status.value
    if (!s || s.modelLoaded || s.state === 'done' || s.state === 'error') stopPolling()
  }, 500)
}

async function triggerDownload(mirror: boolean) {
  loading.value = true
  actionError.value = null
  notice.value = null
  try {
    const res = await fetch(`/api/vector/model/download?mirror=${mirror}`, {
      method: 'POST',
      headers: authHeaders()
    })
    const body = await res.json().catch(() => ({})) as { message?: string }
    if (!res.ok) {
      if (res.status === 403) throw new Error('当前账号没有模型下载权限，请用 admin 或 yiyi_admin 账号登录')
      throw new Error(body.message || `HTTP ${res.status}`)
    }
    notice.value = body.message || '已开始下载'
    startPolling()
  } catch (e) {
    actionError.value = `启动下载失败：${e instanceof Error ? e.message : '未知错误'}`
  } finally {
    loading.value = false
  }
}

function formatMb(mb: number) {
  return mb.toFixed(1) + ' MB'
}

const steps = computed<{ label: string; detail: string; state: StepState }[]>(() => {
  const s = status.value
  const phase = s?.phase ?? (s?.modelLoaded ? 'ready' : 'checking')
  const failed = s?.state === 'error' || phase === 'error'
  const loaded = !!s?.modelLoaded
  const downloading = s?.state === 'downloading'
  const cached = !!s?.cached
  const pct = s?.progressPct ?? 0

  return [
    {
      label: '查询模型状态',
      state: s ? 'done' : 'active',
      detail: s ? '已连接 PLM API' : '正在连接 PLM API...'
    },
    {
      label: '检查本地缓存',
      state: failed ? 'error' : (loaded || downloading || s?.state === 'done' ? 'done' : 'pending'),
      detail: cached ? '命中缓存，无需重复下载' : '未命中，需要下载'
    },
    {
      label: '下载模型文件',
      state: failed ? 'error' : (phase === 'downloading' ? 'active' : (loaded || s?.state === 'done' ? 'done' : 'pending')),
      detail: phase === 'downloading'
        ? `${s?.source ? s.source + ' · ' : ''}${formatMb(s?.downloadedMb ?? 0)} / ${formatMb(s?.totalMb ?? 0)}（${pct.toFixed(1)}%）`
        : (cached ? '缓存命中，已跳过' : '等待开始')
    },
    {
      label: '加载模型到内存',
      state: failed ? 'error' : (loaded ? 'done' : (phase === 'loading' ? 'active' : 'pending')),
      detail: loaded ? '已就绪' : (phase === 'loading' ? '正在加载 ONNX 模型...' : '等待下载完成')
    }
  ]
})

onMounted(async () => {
  await fetchStatus()
  if (status.value?.state === 'downloading') startPolling()
})

onUnmounted(() => {
  stopPolling()
})
</script>

<template>
  <div class="max-w-[640px] space-y-6">
    <!-- Page header -->
    <div>
      <h1 class="text-[18px] font-semibold flex items-center gap-2">
        <Cpu :size="18" class="text-primary" />
        CLIP 模型管理
      </h1>
      <p class="text-[12px] text-muted-foreground mt-1">
        管理「以图搜商品」所需的 CLIP ViT-B/32 视觉模型（约 85 MB）
      </p>
    </div>

    <!-- Error / notice -->
    <div v-if="loadError || actionError || notice" class="space-y-2">
      <div
        v-if="loadError"
        class="flex items-start gap-2 rounded-[var(--radius)] bg-danger/10 border border-danger/20 p-3"
      >
        <XCircle :size="13" class="text-danger shrink-0 mt-0.5" />
        <p class="text-[12px] text-foreground leading-relaxed flex-1">{{ loadError }}</p>
        <button
          class="text-[11px] text-primary hover:underline border-0 bg-transparent cursor-pointer p-0"
          @click="fetchStatus"
        >重试</button>
      </div>
      <div
        v-if="actionError"
        class="flex items-start gap-2 rounded-[var(--radius)] bg-danger/10 border border-danger/20 p-3"
      >
        <XCircle :size="13" class="text-danger shrink-0 mt-0.5" />
        <p class="text-[12px] text-foreground leading-relaxed">{{ actionError }}</p>
      </div>
      <div
        v-if="notice"
        class="flex items-start gap-2 rounded-[var(--radius)] bg-primary/10 border border-primary/20 p-3"
      >
        <CheckCircle :size="13" class="text-primary shrink-0 mt-0.5" />
        <p class="text-[12px] text-foreground leading-relaxed">{{ notice }}</p>
      </div>
    </div>

    <!-- Step progress -->
    <div class="border border-border rounded-[var(--radius-lg)] bg-card p-5 space-y-3">
      <div class="flex items-center justify-between">
        <span class="text-[13px] font-medium">处理进度</span>
        <span v-if="status" class="text-[11px] text-muted-foreground">
          {{ status.phase ?? status.state }}
        </span>
      </div>

      <div v-for="(step, i) in steps" :key="step.label" class="flex items-start gap-3">
        <div class="mt-0.5 shrink-0">
          <Loader2 v-if="step.state === 'active'" :size="16" class="text-primary animate-spin" />
          <CheckCircle v-else-if="step.state === 'done'" :size="16" class="text-success" />
          <XCircle v-else-if="step.state === 'error'" :size="16" class="text-danger" />
          <Circle v-else :size="16" class="text-muted-foreground/50" />
        </div>
        <div class="flex-1 min-w-0">
          <p class="text-[12px] font-medium">{{ i + 1 }}. {{ step.label }}</p>
          <p class="text-[11px] text-muted-foreground truncate" :title="step.detail">{{ step.detail }}</p>
        </div>
      </div>

      <div v-if="status?.state === 'downloading'" class="h-1.5 rounded-full bg-muted overflow-hidden">
        <div
          class="h-full rounded-full bg-primary transition-all duration-300"
          :style="{ width: status.progressPct + '%' }"
        />
      </div>
    </div>

    <!-- Status card -->
    <div class="border border-border rounded-[var(--radius-lg)] bg-card p-5 space-y-4">
      <div class="flex items-center justify-between">
        <span class="text-[13px] font-medium">模型状态</span>
        <button
          v-if="perms.hasPerm('plm:vector:admin')"
          class="text-[11px] text-muted-foreground hover:text-foreground flex items-center gap-1 cursor-pointer border-0 bg-transparent p-0 transition-colors"
          @click="fetchStatus"
        >
          <RefreshCw :size="11" />
          刷新
        </button>
      </div>

      <div v-if="!status" class="flex items-center gap-2 text-[12px] text-muted-foreground">
        <Loader2 :size="13" class="animate-spin" />
        {{ loadError ? '如上所示，未能获取状态' : '正在获取状态...' }}
      </div>

      <template v-else>
        <!-- Loaded -->
        <div v-if="status.modelLoaded" class="flex items-center gap-2.5">
          <CheckCircle :size="18" class="text-success shrink-0" />
          <div>
            <p class="text-[13px] font-medium text-foreground">模型已加载</p>
            <p class="text-[11px] text-muted-foreground">CLIP ViT-B/32 已就绪，以图搜商品功能可正常使用</p>
            <p v-if="status.modelPath" class="text-[11px] text-muted-foreground truncate" :title="status.modelPath">
              缓存：{{ status.modelPath }}
            </p>
          </div>
          <BadgeVue variant="success" class="ml-auto shrink-0">已就绪</BadgeVue>
        </div>

        <!-- Not loaded / error -->
        <div v-else-if="status.state === 'idle' || status.state === 'error'" class="flex items-center gap-2.5">
          <XCircle :size="18" class="text-danger shrink-0" />
          <div class="flex-1 min-w-0">
            <p class="text-[13px] font-medium text-foreground">模型未加载</p>
            <p class="text-[11px] text-muted-foreground">需要下载模型文件后方可使用以图搜商品</p>
            <p v-if="status.error" class="text-[11px] text-danger mt-0.5 truncate">{{ status.error }}</p>
          </div>
          <BadgeVue variant="danger" class="ml-auto shrink-0">未就绪</BadgeVue>
        </div>

        <!-- Done but not yet loaded -->
        <div v-else-if="status.state === 'done'" class="flex items-center gap-2.5">
          <CheckCircle :size="18" class="text-success shrink-0" />
          <div>
            <p class="text-[13px] font-medium text-foreground">下载完成</p>
            <p class="text-[11px] text-muted-foreground">
              {{ status.phase === 'loading' ? '正在加载 ONNX 模型...' : '模型文件已下载，正在热加载...' }}
            </p>
          </div>
        </div>

        <!-- Downloading -->
        <div v-else-if="status.state === 'downloading'" class="space-y-3">
          <div class="flex items-center gap-2.5">
            <Loader2 :size="18" class="text-primary animate-spin shrink-0" />
            <div class="flex-1">
              <p class="text-[13px] font-medium text-foreground">
                {{ status.phase === 'verifying' ? '校验文件并落盘...' : (status.phase === 'loading' ? '加载模型...' : '下载中...') }}
              </p>
              <p class="text-[11px] text-muted-foreground">
                <template v-if="status.source">{{ status.source }} · </template>
                {{ formatMb(status.downloadedMb) }}
                <template v-if="status.totalMb > 0"> / {{ formatMb(status.totalMb) }}</template>
              </p>
            </div>
            <BadgeVue variant="info" class="shrink-0">{{ status.progressPct.toFixed(1) }}%</BadgeVue>
          </div>
        </div>
      </template>
    </div>

    <!-- Download section -->
    <div
      v-if="status && !status.modelLoaded && status.state !== 'downloading' && status.state !== 'done'"
      class="border border-border rounded-[var(--radius-lg)] bg-card p-5 space-y-4"
    >
      <div>
        <p class="text-[13px] font-medium">下载模型</p>
        <p class="text-[12px] text-muted-foreground mt-0.5">
          模型来源：HuggingFace <span class="font-mono text-[11px]">Xenova/clip-vit-base-patch32</span>
        </p>
      </div>

      <div class="flex items-start gap-2.5 rounded-[var(--radius)] bg-warning/10 border border-warning/20 p-3">
        <AlertTriangle :size="13" class="text-warning shrink-0 mt-0.5" />
        <p class="text-[12px] text-foreground leading-relaxed">
          若访问 HuggingFace 速度慢，请使用镜像源（国内推荐）。
          下载完成后模型自动热加载，无需重启服务；文件会缓存在本机，重启或重新编译后自动复用，不会重复下载。
        </p>
      </div>

      <div class="flex gap-3">
        <ButtonVue
          :disabled="loading"
          class="flex-1"
          @click="triggerDownload(false)"
        >
          <Download :size="13" class="mr-1" />
          官方源下载
        </ButtonVue>
        <ButtonVue
          :disabled="loading"
          variant="outline"
          class="flex-1"
          @click="triggerDownload(true)"
        >
          <Download :size="13" class="mr-1" />
          镜像源下载（推荐）
        </ButtonVue>
      </div>
    </div>

    <!-- Model info -->
    <div class="border border-border rounded-[var(--radius-lg)] bg-card p-5 space-y-3">
      <p class="text-[13px] font-medium">模型说明</p>
      <div class="grid grid-cols-2 gap-x-6 gap-y-2 text-[12px]">
        <div class="flex items-center justify-between">
          <span class="text-muted-foreground">模型名称</span>
          <span class="font-mono text-[11px]">CLIP ViT-B/32</span>
        </div>
        <div class="flex items-center justify-between">
          <span class="text-muted-foreground">文件大小</span>
          <span class="font-mono-tnum text-[11px]">≈ 85 MB</span>
        </div>
        <div class="flex items-center justify-between">
          <span class="text-muted-foreground">格式</span>
          <span class="font-mono text-[11px]">ONNX</span>
        </div>
        <div class="flex items-center justify-between">
          <span class="text-muted-foreground">用途</span>
          <span class="text-[11px]">以图搜商品</span>
        </div>
      </div>
    </div>
  </div>
</template>
