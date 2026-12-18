<script setup lang="ts">
import { ref, computed, onMounted } from 'vue'
import { RefreshCw, AlertTriangle, CheckCircle, Clock, ExternalLink } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getSalesWorkbench } from '@/api/workbench'
import type { SalesWorkbenchView, WorkbenchStage } from '@/api/workbench/types'

const loading = ref(false)
const error = ref('')
const view = ref<SalesWorkbenchView | null>(null)

async function load() {
  loading.value = true
  error.value = ''
  try {
    view.value = await getSalesWorkbench()
  } catch (e) {
    error.value = e instanceof Error ? e.message : '加载失败'
  } finally {
    loading.value = false
  }
}
onMounted(load)

const summaryCards = computed(() => {
  const s = view.value?.summary
  return [
    { label: '在跟订单', value: s?.orderCount ?? 0, sub: `合同金额 ¥${(s?.totalAmount ?? 0).toLocaleString('zh-CN')}` },
    { label: '物料齐套', value: s?.kitCompleteCount ?? 0, sub: '齐套率 100% 的订单' },
    { label: '已排产', value: s?.scheduledCount ?? 0, sub: '有已排产工单的订单' },
    { label: '异常', value: s?.anomalyCount ?? 0, sub: `上游降级 ${s?.degradedCount ?? 0} 项` },
  ]
})

function stageStyle(state: string): { dot: string; text: string } {
  switch (state) {
    case 'done': return { dot: 'bg-[var(--success)]', text: 'text-foreground' }
    case 'active': return { dot: 'bg-[var(--info)]', text: 'text-foreground' }
    case 'error': return { dot: 'bg-[var(--danger)]', text: 'text-[var(--danger)]' }
    case 'warn': return { dot: 'bg-[var(--warning)]', text: 'text-[var(--warning)]' }
    default: return { dot: 'bg-[var(--muted-foreground)]', text: 'text-muted-foreground' }
  }
}

function stageIcon(state: string) {
  if (state === 'done') return CheckCircle
  if (state === 'error' || state === 'warn') return AlertTriangle
  return Clock
}

function fmtTime(iso?: string | null) {
  if (!iso) return '—'
  return iso.slice(0, 16).replace('T', ' ')
}

function fmtDate(iso?: string | null) {
  if (!iso) return '—'
  return iso.slice(0, 10)
}

function money(n?: number | null) {
  return '¥' + (n ?? 0).toLocaleString('zh-CN', { maximumFractionDigits: 2 })
}

const payments = computed(() => view.value?.payments ?? null)
const payWindows = computed(() => payments.value?.windows ?? [])

function stageLine(order: { stages: WorkbenchStage[] }) {
  return order.stages
}
</script>

<template>
  <div class="h-full flex flex-col min-h-0">
    <PageHeader title="销售流程看板" sub="订单 → 物料齐套 → 排产 → 生产 → 出库，一屏跟踪履约；异常可直接跳到对应系统处理">
      <template #actions>
        <span v-if="view" class="text-[11px] text-muted-foreground mr-1">更新于 {{ fmtTime(view.generatedAt) }}</span>
        <button
          class="flex items-center gap-1.5 h-8 px-3 rounded-[var(--radius)] border border-border text-[12px] text-muted-foreground hover:text-foreground hover:bg-muted transition-colors cursor-pointer bg-transparent disabled:opacity-60"
          :disabled="loading"
          @click="load"
        >
          <RefreshCw :size="13" :class="loading ? 'animate-spin' : ''" />
          刷新
        </button>
      </template>
    </PageHeader>

    <div class="flex-1 overflow-y-auto p-5 space-y-4 scrollbar-thin">
      <div v-if="error" class="flex items-center gap-2 text-[12px] text-[var(--danger)] bg-[color-mix(in_oklch,var(--danger)_10%,transparent)] border border-[color-mix(in_oklch,var(--danger)_30%,transparent)] rounded-[var(--radius)] px-3 py-2">
        <AlertTriangle :size="14" /> {{ error }}
      </div>

      <div v-if="view?.ordersError" class="flex items-center gap-2 text-[12px] text-[var(--warning)] bg-[color-mix(in_oklch,var(--warning)_12%,transparent)] border border-[color-mix(in_oklch,var(--warning)_30%,transparent)] rounded-[var(--radius)] px-3 py-2">
        <AlertTriangle :size="14" /> OMS 订单取数不可用：{{ view.ordersError }}（其余区块仍可刷新重试）
      </div>

      <!-- 汇总 -->
      <div class="grid grid-cols-2 md:grid-cols-4 gap-3">
        <div v-for="c in summaryCards" :key="c.label" class="bg-card border border-border rounded-[var(--radius-lg)] px-4 py-3">
          <div class="text-[11px] text-muted-foreground">{{ c.label }}</div>
          <div class="text-[22px] font-semibold leading-tight mt-0.5 font-mono-tnum">{{ c.value }}</div>
          <div class="text-[10.5px] text-muted-foreground mt-0.5">{{ c.sub }}</div>
        </div>
      </div>

      <!-- 货款动向（YE-31）：定金 / 已结单 / 未收 + 四窗口成交量与回款 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="flex flex-wrap items-center gap-x-2 gap-y-1 px-4 py-2.5 border-b border-border">
          <span class="text-[13px] font-semibold text-foreground">货款动向</span>
          <span class="text-[11px] text-muted-foreground">定金 / 已结单 / 待收余额 · 本月 / 本季度 / 半年 / 上年成交量（FIN 实时聚合）</span>
          <span v-if="payments?.asOfDate" class="ml-auto text-[10.5px] text-muted-foreground">截至 {{ fmtDate(payments.asOfDate) }}</span>
        </div>

        <div v-if="!payments || !payments.ok"
             class="flex items-center gap-2 text-[12px] text-[var(--warning)] bg-[color-mix(in_oklch,var(--warning)_10%,transparent)] px-4 py-2.5">
          <AlertTriangle :size="14" />
          FIN 货款数据暂不可用：{{ payments?.error || '上游未返回数据' }}（订单履约区块仍可刷新重试）
        </div>

        <template v-else>
          <div class="grid grid-cols-1 md:grid-cols-3 gap-3 px-4 pt-3">
            <div class="rounded-[var(--radius)] border border-border bg-[var(--subtle)] px-3 py-2.5">
              <div class="text-[11px] text-muted-foreground">已收定金</div>
              <div class="text-[20px] font-semibold font-mono-tnum mt-0.5 text-foreground">{{ money(payments.depositAmount) }}</div>
              <div class="text-[10.5px] text-muted-foreground mt-0.5">{{ payments.depositCount }} 笔 · 收款类型为定金</div>
            </div>
            <div class="rounded-[var(--radius)] border border-border bg-[var(--subtle)] px-3 py-2.5">
              <div class="text-[11px] text-muted-foreground">已结单</div>
              <div class="text-[20px] font-semibold font-mono-tnum mt-0.5 text-[var(--success)]">{{ money(payments.settledAmount) }}</div>
              <div class="text-[10.5px] text-muted-foreground mt-0.5">{{ payments.settledCount }} 单 · 货款已全额收清</div>
            </div>
            <div class="rounded-[var(--radius)] border border-border bg-[var(--subtle)] px-3 py-2.5">
              <div class="text-[11px] text-muted-foreground">待收余额</div>
              <div class="text-[20px] font-semibold font-mono-tnum mt-0.5" :class="payments.outstandingAmount > 0 ? 'text-[var(--warning)]' : 'text-foreground'">{{ money(payments.outstandingAmount) }}</div>
              <div class="text-[10.5px] text-muted-foreground mt-0.5">{{ payments.outstandingCount }} 单未结清 · 含定金待收尾款</div>
            </div>
          </div>

          <div class="grid grid-cols-2 lg:grid-cols-4 gap-3 px-4 pt-3">
            <div v-for="w in payWindows" :key="w.key" class="rounded-[var(--radius)] border border-border px-3 py-2.5">
              <div class="flex items-center gap-1.5 text-[11px] text-muted-foreground">
                {{ w.label }}<span class="text-[10px] opacity-70">成交量</span>
              </div>
              <div class="text-[18px] font-semibold font-mono-tnum mt-0.5 text-foreground">{{ money(w.dealAmount) }}</div>
              <div class="text-[10.5px] text-muted-foreground mt-0.5">{{ w.dealCount }} 单 · 回款 {{ money(w.receivedAmount) }}</div>
            </div>
          </div>

          <div v-if="payments.deposits.length || payments.settledInvoices.length || payments.openInvoices.length"
               class="px-4 py-3 space-y-1.5">
            <div v-for="d in payments.deposits" :key="'dep-' + d.receiptNo"
                 class="flex flex-wrap items-center gap-2 text-[11.5px] text-foreground">
              <span class="text-[10px] px-1.5 py-0.5 rounded bg-primary-soft text-[var(--primary-soft-fg)]">定金</span>
              <span>{{ d.customerName }}</span>
              <span class="font-mono-tnum text-muted-foreground">{{ d.receiptNo }} → {{ d.invoiceNo }}</span>
              <span class="ml-auto font-mono-tnum">{{ money(d.amount) }} · {{ fmtDate(d.receiptDate) }}</span>
            </div>
            <div v-for="s in payments.settledInvoices" :key="'set-' + s.invoiceNo"
                 class="flex flex-wrap items-center gap-2 text-[11.5px] text-foreground">
              <span class="text-[10px] px-1.5 py-0.5 rounded bg-[color-mix(in_oklch,var(--success)_16%,transparent)] text-[var(--success)]">已结单</span>
              <span>{{ s.customerName }}</span>
              <span class="font-mono-tnum text-muted-foreground">{{ s.invoiceNo }}</span>
              <span class="ml-auto font-mono-tnum">{{ money(s.amount) }} · 结清 {{ fmtDate(s.settledAt) }}</span>
            </div>
            <div v-for="o in payments.openInvoices" :key="'open-' + o.invoiceNo"
                 class="flex flex-wrap items-center gap-2 text-[11.5px] text-foreground">
              <span class="text-[10px] px-1.5 py-0.5 rounded bg-[color-mix(in_oklch,var(--warning)_18%,transparent)] text-[var(--warning)]">待收</span>
              <span>{{ o.customerName }}</span>
              <span class="font-mono-tnum text-muted-foreground">{{ o.invoiceNo }} · 已收 {{ money(o.receivedAmount) }} / 应收 {{ money(o.amount) }}</span>
              <span class="ml-auto font-mono-tnum text-[var(--warning)]">还差 {{ money(o.outstanding) }}</span>
            </div>
          </div>
        </template>
      </div>

      <!-- 空态 -->
      <div v-if="!loading && view && view.orders.length === 0 && !view.ordersError"
           class="bg-card border border-border rounded-[var(--radius-lg)] px-4 py-10 text-center text-[12px] text-muted-foreground">
        当前账号下暂无可跟踪的订单
      </div>

      <!-- 订单卡片 -->
      <div v-for="o in view?.orders ?? []" :key="o.orderId" class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <!-- 头部 -->
        <div class="flex flex-wrap items-center gap-x-4 gap-y-1 px-4 py-3 border-b border-border">
          <div class="min-w-0">
            <div class="flex items-center gap-2">
              <span class="text-[13px] font-semibold text-foreground truncate">{{ o.customerName }}</span>
              <span class="text-[10.5px] px-1.5 py-0.5 rounded bg-primary-soft text-[var(--primary-soft-fg)]">{{ o.status === 'paid' ? '已付款待发货' : o.status }}</span>
            </div>
            <div class="text-[11px] text-muted-foreground font-mono-tnum mt-0.5">
              {{ o.orderNo }} · 平台单号 {{ o.externalOrderNo }} · 下单 {{ fmtTime(o.orderDate) }}
            </div>
          </div>
          <div class="ml-auto flex items-center gap-3">
            <div class="text-right">
              <div class="text-[14px] font-semibold font-mono-tnum">¥{{ o.totalAmount.toLocaleString('zh-CN') }}</div>
              <div class="text-[10.5px] text-muted-foreground">已收 ¥{{ o.paidAmount.toLocaleString('zh-CN') }}</div>
            </div>
          </div>
        </div>

        <!-- 订单行 -->
        <div class="px-4 pt-3 pb-1 flex flex-wrap gap-x-4 gap-y-1 text-[11.5px] text-muted-foreground">
          <span v-for="l in o.lines" :key="l.skuCode" class="inline-flex items-center gap-1.5">
            <span class="text-foreground">{{ l.productName }}</span>
            <span class="font-mono-tnum">{{ l.skuCode }}</span>
            <span>× {{ l.quantity }}</span>
          </span>
        </div>

        <!-- 五步流程 -->
        <div class="px-4 py-3 grid grid-cols-2 lg:grid-cols-5 gap-2">
          <div v-for="(st, i) in stageLine(o)" :key="st.key"
               class="relative rounded-[var(--radius)] border border-border bg-[var(--subtle)] px-3 py-2">
            <div class="flex items-center gap-1.5">
              <span class="w-1.5 h-1.5 rounded-full" :class="stageStyle(st.state).dot"></span>
              <span class="text-[11px] font-medium text-muted-foreground">{{ i + 1 }}. {{ st.label }}</span>
              <component :is="stageIcon(st.state)" :size="12" class="ml-auto" :class="stageStyle(st.state).text" />
            </div>
            <div class="text-[11.5px] mt-1 leading-snug break-words" :class="stageStyle(st.state).text">{{ st.text }}</div>
          </div>
        </div>

        <!-- 缺料明细（齐套不齐时） -->
        <template v-for="l in o.lines" :key="`k-${l.skuCode}`">
          <div v-if="l.kitting.ok && !l.kitting.complete && l.kitting.shortages.length"
               class="mx-4 mb-2 rounded-[var(--radius)] border border-[color-mix(in_oklch,var(--danger)_30%,transparent)] overflow-hidden">
            <div class="px-3 py-1.5 text-[11px] font-medium text-[var(--danger)] bg-[color-mix(in_oklch,var(--danger)_8%,transparent)]">
              {{ l.skuCode }} 缺料明细
            </div>
            <table class="w-full text-[11px]">
              <thead class="text-muted-foreground">
                <tr>
                  <th class="text-left font-normal px-3 py-1">物料</th>
                  <th class="text-right font-normal px-3 py-1">毛需求</th>
                  <th class="text-right font-normal px-3 py-1">可用库存</th>
                  <th class="text-right font-normal px-3 py-1">缺口</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="s in l.kitting.shortages" :key="s.materialCode" class="border-t border-border">
                  <td class="px-3 py-1"><span class="font-mono-tnum">{{ s.materialCode }}</span> {{ s.materialName }}</td>
                  <td class="px-3 py-1 text-right font-mono-tnum">{{ s.required }} {{ s.unit }}</td>
                  <td class="px-3 py-1 text-right font-mono-tnum">{{ s.available }} {{ s.unit }}</td>
                  <td class="px-3 py-1 text-right font-mono-tnum text-[var(--danger)]">{{ s.shortage }} {{ s.unit }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </template>

        <!-- 异常与跳转 -->
        <div v-if="o.anomalies.length" class="px-4 pb-2 space-y-1.5">
          <div v-for="(a, idx) in o.anomalies" :key="idx"
               class="flex flex-wrap items-center gap-2 text-[11.5px] rounded-[var(--radius)] px-3 py-1.5"
               :class="a.level === 'error'
                 ? 'bg-[color-mix(in_oklch,var(--danger)_8%,transparent)] text-[var(--danger)]'
                 : 'bg-[color-mix(in_oklch,var(--warning)_10%,transparent)] text-[var(--warning)]'">
            <AlertTriangle :size="12" />
            <span class="flex-1 min-w-0">{{ a.message }}</span>
            <a v-if="a.linkUrl" :href="a.linkUrl" target="_blank" rel="noopener"
               class="inline-flex items-center gap-1 underline underline-offset-2 hover:opacity-80">
              {{ a.linkLabel || `去 ${a.system} 查看` }} <ExternalLink :size="11" />
            </a>
          </div>
        </div>

        <!-- 快捷入口 -->
        <div class="flex flex-wrap items-center gap-3 px-4 py-2.5 border-t border-border bg-[var(--subtle)]">
          <span class="text-[10.5px] text-muted-foreground">跳转查看：</span>
          <a v-for="link in o.links" :key="link.system + link.label" :href="link.url" target="_blank" rel="noopener"
             class="inline-flex items-center gap-1 text-[11.5px] text-primary hover:underline underline-offset-2">
            <span class="text-[10px] px-1 py-0.5 rounded bg-card border border-border text-muted-foreground">{{ link.system }}</span>
            {{ link.label }} <ExternalLink :size="11" />
          </a>
        </div>
      </div>
    </div>
  </div>
</template>
