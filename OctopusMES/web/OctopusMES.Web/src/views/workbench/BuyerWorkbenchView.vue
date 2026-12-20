<script setup lang="ts">
import { ref, onMounted, computed } from 'vue'
import { useRouter } from 'vue-router'
import {
  RefreshCw, FileText, Send, Scale, Award, ShoppingCart, Clock, AlertTriangle,
  Wrench, Activity, ShieldAlert, CheckCircle2, ArrowRight,
} from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getBuyerWorkbench } from '@/api/workbench'
import type { BuyerWorkbenchView } from '@/api/workbench/types'
import { rfqStatusLabel } from '@/api/rfq/types'
import { defectTypeLabel, dispositionLabel } from '@/api/iqc/types'
import { categoryLabel } from '@/api/supplier/types'
import { fmtDate, fmtMoney, fmtPct, fmtQty, fmtTime, messageOf } from '@/utils/format'

const router = useRouter()
const view = ref<BuyerWorkbenchView | null>(null)
const loading = ref(false)
const error = ref('')

async function load() {
  loading.value = true
  error.value = ''
  try {
    view.value = await getBuyerWorkbench()
  } catch (e) {
    error.value = messageOf(e)
  } finally {
    loading.value = false
  }
}

onMounted(load)

const todoCards = computed(() => {
  const v = view.value
  return [
    { key: 'draft', label: '草稿询价', value: v?.draftRfq ?? 0, icon: FileText, cls: 'bg-muted text-muted-foreground', path: '/rfq' },
    { key: 'sent', label: '已发待报价', value: v?.sentRfq ?? 0, icon: Send, cls: 'bg-[color-mix(in_oklch,var(--warning)_14%,transparent)] text-[var(--warning)]', path: '/rfq' },
    { key: 'quoted', label: '已报待定标', value: v?.quotedRfq ?? 0, icon: Scale, cls: 'bg-[color-mix(in_oklch,var(--info)_14%,transparent)] text-[var(--info)]', path: '/rfq' },
    { key: 'awarded', label: '已定标待转单', value: v?.awardedRfq ?? 0, icon: Award, cls: 'bg-primary-soft text-[var(--primary-soft-fg)]', path: '/rfq' },
    { key: 'converted', label: '已转采购单', value: v?.convertedRfq ?? 0, icon: ShoppingCart, cls: 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]', path: '/purchase' },
  ]
})
</script>

<template>
  <div>
    <PageHeader
      :title="view?.buyerName ? `${view.buyerName}的采购工作台` : '采购工作台'"
      :sub="view ? `RFQ 待办 · 报价到期 · 交期逾期 · 来料异常 · 供应商绩效 · 模具概览（${view.scopeAll ? '管理员全量视角' : '仅本人询价'}）` : 'RFQ 待办 · 报价到期 · 交期逾期 · 来料异常'"
    >
      <template #actions>
        <button class="flex items-center gap-1.5 h-8 px-3 border border-input rounded-[var(--radius)] text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" :disabled="loading" @click="load">
          <RefreshCw :size="13" :class="loading ? 'animate-spin' : ''" />刷新
        </button>
        <button class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0" @click="router.push('/rfq')">
          <FileText :size="13" />询价管理
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-4">
      <div v-if="error" class="px-3 py-2 rounded-[var(--radius)] bg-[color-mix(in_oklch,var(--danger)_12%,transparent)] text-[var(--danger)] text-[12px] flex items-center justify-between">
        <span>{{ error }}</span>
        <button class="text-[11px] underline cursor-pointer border-0 bg-transparent text-current" @click="load">重试</button>
      </div>

      <div v-if="loading && !view" class="bg-card border border-border rounded-[var(--radius-lg)] py-16 text-center text-[13px] text-muted-foreground">加载中...</div>

      <template v-else-if="view">
        <!-- 待办卡片 -->
        <div class="grid grid-cols-5 gap-3">
          <div
            v-for="c in todoCards"
            :key="c.key"
            class="bg-card border border-border rounded-[var(--radius-lg)] p-4 cursor-pointer hover:border-primary/40 transition-colors"
            @click="router.push(c.path)"
          >
            <div class="flex items-start justify-between mb-2">
              <span class="text-[12px] text-muted-foreground">{{ c.label }}</span>
              <div :class="[c.cls, 'w-7 h-7 rounded-lg flex items-center justify-center']">
                <component :is="c.icon" :size="14" />
              </div>
            </div>
            <div class="text-[22px] font-semibold text-foreground font-mono-tnum">{{ c.value }}</div>
          </div>
        </div>

        <div class="grid grid-cols-3 gap-4 items-start">
          <!-- 左：待办清单 -->
          <div class="col-span-2 space-y-4">
            <!-- 报价到期提醒 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
              <div class="px-4 py-2.5 border-b border-border flex items-center justify-between">
                <h2 class="text-[13px] font-semibold text-foreground flex items-center gap-1.5"><Clock :size="14" class="text-muted-foreground" />报价到期提醒（7 天内 / 已过期）</h2>
                <span class="text-[11px] text-muted-foreground">{{ view.dueQuotes.length }} 条</span>
              </div>
              <div v-if="view.dueQuotes.length === 0" class="px-4 py-6 text-center text-[12px] text-muted-foreground">暂无临近到期的报价</div>
              <table v-else class="w-full border-collapse">
                <thead>
                  <tr class="bg-[var(--subtle)] border-b border-border">
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">询价单</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">供应商</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">有效期至</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">状态</th>
                  </tr>
                </thead>
                <tbody>
                  <tr
                    v-for="(d, i) in view.dueQuotes"
                    :key="`${d.rfqId}-${d.supplierId}-${i}`"
                    class="border-b border-border last:border-0 hover:bg-[var(--subtle)] cursor-pointer"
                    @click="router.push(`/rfq/${d.rfqId}`)"
                  >
                    <td class="px-3 py-2">
                      <div class="text-[12px] text-foreground font-medium">{{ d.title }}</div>
                      <div class="text-[11px] font-mono-tnum text-muted-foreground">{{ d.rfqCode }}</div>
                    </td>
                    <td class="px-3 py-2 text-[12px] text-foreground">{{ d.supplierName }}</td>
                    <td class="px-3 py-2 text-[12px] font-mono-tnum text-muted-foreground">{{ fmtDate(d.validUntil) }}</td>
                    <td class="px-3 py-2">
                      <span v-if="d.expired" class="inline-flex items-center px-2 py-0.5 rounded-full text-[10.5px] font-medium bg-[color-mix(in_oklch,var(--danger)_14%,transparent)] text-[var(--danger)]">已过期</span>
                      <span v-else class="inline-flex items-center px-2 py-0.5 rounded-full text-[10.5px] font-medium bg-[color-mix(in_oklch,var(--warning)_14%,transparent)] text-[var(--warning)]">即将到期</span>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>

            <!-- 逾期里程碑 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
              <div class="px-4 py-2.5 border-b border-border flex items-center justify-between">
                <h2 class="text-[13px] font-semibold text-foreground flex items-center gap-1.5"><AlertTriangle :size="14" class="text-[var(--warning)]" />交期里程碑逾期（开模 → 泥样 → 注塑 → 上色 → 组装 → 包装）</h2>
                <span class="text-[11px] text-muted-foreground">{{ view.overdueMilestones.length }} 条</span>
              </div>
              <div v-if="view.overdueMilestones.length === 0" class="px-4 py-6 text-center text-[12px] text-muted-foreground">暂无逾期里程碑</div>
              <table v-else class="w-full border-collapse">
                <thead>
                  <tr class="bg-[var(--subtle)] border-b border-border">
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">采购单</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">供应商</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">阶段</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">计划日期</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">备注</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="m in view.overdueMilestones" :key="m.milestoneId" class="border-b border-border last:border-0">
                    <td class="px-3 py-2 text-[12px] font-mono-tnum text-foreground">{{ m.purchaseCode || `PO#${m.purchaseId}` }}</td>
                    <td class="px-3 py-2 text-[12px] text-muted-foreground">{{ m.supplierName || '—' }}</td>
                    <td class="px-3 py-2 text-[12px] text-foreground font-medium">
                      {{ m.sequence }}. {{ m.name }}
                      <span class="ml-1 inline-flex items-center px-1.5 py-0.5 rounded text-[10px] font-medium bg-[color-mix(in_oklch,var(--danger)_14%,transparent)] text-[var(--danger)]">已逾期</span>
                    </td>
                    <td class="px-3 py-2 text-[12px] font-mono-tnum text-muted-foreground">{{ fmtDate(m.plannedDate) }}</td>
                    <td class="px-3 py-2 text-[11.5px] text-muted-foreground">{{ m.note || '—' }}</td>
                  </tr>
                </tbody>
              </table>
            </div>

            <!-- 待处理 IQC 异常 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
              <div class="px-4 py-2.5 border-b border-border flex items-center justify-between">
                <h2 class="text-[13px] font-semibold text-foreground flex items-center gap-1.5"><ShieldAlert :size="14" class="text-[var(--danger)]" />待处理来料检验异常（刮花 / 色差 / 烫金偏移）</h2>
                <button class="text-[11px] text-primary hover:underline cursor-pointer border-0 bg-transparent" @click="router.push('/iqc')">前往来料检验 →</button>
              </div>
              <div v-if="view.pendingIqc.length === 0" class="px-4 py-6 text-center text-[12px] text-muted-foreground">暂无待处理异常</div>
              <table v-else class="w-full border-collapse">
                <thead>
                  <tr class="bg-[var(--subtle)] border-b border-border">
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">检验单</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">采购单 / 供应商</th>
                    <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium">抽检 / 不良</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">不良类型</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">处置 / 补货交期</th>
                  </tr>
                </thead>
                <tbody>
                  <tr
                    v-for="i in view.pendingIqc"
                    :key="i.inspectionId"
                    class="border-b border-border last:border-0 hover:bg-[var(--subtle)] cursor-pointer"
                    @click="router.push('/iqc')"
                  >
                    <td class="px-3 py-2">
                      <div class="text-[12px] font-mono-tnum text-foreground">{{ i.inspectionCode }}</div>
                      <div class="text-[10.5px] text-muted-foreground">{{ fmtDate(i.inspectedAt) }}</div>
                    </td>
                    <td class="px-3 py-2">
                      <div class="text-[12px] text-foreground">{{ i.purchaseCode || `PO#${i.purchaseId}` }}</div>
                      <div class="text-[11px] text-muted-foreground">{{ i.supplierName || '—' }}</div>
                    </td>
                    <td class="px-3 py-2 text-[12px] text-right font-mono-tnum">
                      <span class="text-foreground">{{ fmtQty(i.inspectedQty) }}</span>
                      <span class="text-muted-foreground"> / </span>
                      <span class="text-[var(--danger)] font-medium">{{ fmtQty(i.defectQty) }}</span>
                    </td>
                    <td class="px-3 py-2 text-[12px] text-foreground">{{ defectTypeLabel[i.defectType] || i.defectType }}</td>
                    <td class="px-3 py-2">
                      <span class="inline-flex items-center px-1.5 py-0.5 rounded text-[10.5px] font-medium bg-[color-mix(in_oklch,var(--warning)_14%,transparent)] text-[var(--warning)]">{{ dispositionLabel[i.disposition] || i.disposition }}</span>
                      <span class="ml-1.5 text-[11px] font-mono-tnum text-muted-foreground">{{ i.replacementDueDate ? `补货 ${fmtDate(i.replacementDueDate)}` : '—' }}</span>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>

            <!-- 询价单列表 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
              <div class="px-4 py-2.5 border-b border-border flex items-center justify-between">
                <h2 class="text-[13px] font-semibold text-foreground">我的询价单</h2>
                <button class="text-[11px] text-primary hover:underline cursor-pointer border-0 bg-transparent" @click="router.push('/rfq')">全部询价 →</button>
              </div>
              <div v-if="view.rfqs.length === 0" class="px-4 py-6 text-center text-[12px] text-muted-foreground">暂无询价单</div>
              <table v-else class="w-full border-collapse">
                <thead>
                  <tr class="bg-[var(--subtle)] border-b border-border">
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">询价单</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">状态</th>
                    <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium">首单量</th>
                    <th class="text-center text-[11px] text-muted-foreground px-3 py-2 font-medium">已报 / 邀价</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">中标</th>
                    <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium">更新</th>
                  </tr>
                </thead>
                <tbody>
                  <tr
                    v-for="r in view.rfqs"
                    :key="r.rfqId"
                    class="border-b border-border last:border-0 hover:bg-[var(--subtle)] cursor-pointer"
                    @click="router.push(`/rfq/${r.rfqId}`)"
                  >
                    <td class="px-3 py-2">
                      <div class="text-[12px] text-foreground font-medium">{{ r.title }}</div>
                      <div class="text-[11px] font-mono-tnum text-muted-foreground">{{ r.rfqCode }}</div>
                    </td>
                    <td class="px-3 py-2 text-[12px] text-muted-foreground">{{ rfqStatusLabel[r.status] }}</td>
                    <td class="px-3 py-2 text-[12px] text-right font-mono-tnum text-foreground">{{ fmtQty(r.estFirstBatchQty) }}</td>
                    <td class="px-3 py-2 text-[12px] text-center font-mono-tnum">
                      <span class="text-[var(--success)] font-medium">{{ r.submittedQuoteCount }}</span>
                      <span class="text-muted-foreground"> / {{ r.quoteCount }}</span>
                    </td>
                    <td class="px-3 py-2 text-[12px] text-foreground">{{ r.awardSupplierName || '—' }}</td>
                    <td class="px-3 py-2 text-[12px] text-right font-mono-tnum text-muted-foreground">{{ fmtTime(r.updatedAt) }}</td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>

          <!-- 右：指标与快捷入口 -->
          <div class="space-y-4">
            <!-- 模具概览 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
              <div class="flex items-center justify-between mb-3">
                <h2 class="text-[13px] font-semibold text-foreground flex items-center gap-1.5"><Wrench :size="14" class="text-muted-foreground" />模具台账概览</h2>
                <button class="text-[11px] text-primary hover:underline cursor-pointer border-0 bg-transparent" @click="router.push('/tooling')">管理 →</button>
              </div>
              <div class="grid grid-cols-3 gap-2">
                <div class="rounded-[var(--radius)] bg-[var(--subtle)] p-2.5">
                  <div class="text-[10.5px] text-muted-foreground">模具总数</div>
                  <div class="text-[17px] font-semibold font-mono-tnum text-foreground">{{ view.toolings.total }}</div>
                </div>
                <div class="rounded-[var(--radius)] bg-[var(--subtle)] p-2.5">
                  <div class="text-[10.5px] text-muted-foreground">开模中</div>
                  <div class="text-[17px] font-semibold font-mono-tnum text-foreground">{{ view.toolings.inProgress }}</div>
                </div>
                <div class="rounded-[var(--radius)] bg-[var(--subtle)] p-2.5">
                  <div class="text-[10.5px] text-muted-foreground">试模 / 量产</div>
                  <div class="text-[17px] font-semibold font-mono-tnum text-foreground">{{ view.toolings.trial + view.toolings.massProduction }}</div>
                </div>
                <div class="rounded-[var(--radius)] bg-[var(--subtle)] p-2.5">
                  <div class="text-[10.5px] text-muted-foreground">待开模</div>
                  <div class="text-[17px] font-semibold font-mono-tnum text-foreground">{{ view.toolings.pending }}</div>
                </div>
                <div class="rounded-[var(--radius)] bg-[var(--subtle)] p-2.5">
                  <div class="text-[10.5px] text-muted-foreground">隐藏款独立模</div>
                  <div class="text-[17px] font-semibold font-mono-tnum text-[var(--warning)]">{{ view.toolings.hiddenVariantCount }}</div>
                </div>
                <div class="rounded-[var(--radius)] bg-[var(--subtle)] p-2.5">
                  <div class="text-[10.5px] text-muted-foreground">模具总投入</div>
                  <div class="text-[13px] font-semibold font-mono-tnum text-foreground leading-6">{{ fmtMoney(view.toolings.totalCost) }}</div>
                </div>
              </div>
            </div>

            <!-- 供应商绩效 Top -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
              <div class="px-4 py-2.5 border-b border-border flex items-center justify-between">
                <h2 class="text-[13px] font-semibold text-foreground flex items-center gap-1.5"><Activity :size="14" class="text-muted-foreground" />供应商绩效 Top</h2>
                <button class="text-[11px] text-primary hover:underline cursor-pointer border-0 bg-transparent" @click="router.push('/supplier-scorecard')">全部绩效 →</button>
              </div>
              <div v-if="view.suppliers.length === 0" class="px-4 py-6 text-center text-[12px] text-muted-foreground">暂无绩效数据</div>
              <div v-else class="divide-y divide-border">
                <div v-for="s in view.suppliers" :key="s.supplierId" class="px-4 py-2.5">
                  <div class="flex items-center justify-between gap-2">
                    <div class="min-w-0">
                      <div class="text-[12px] font-medium text-foreground truncate">{{ s.supplierName }}</div>
                      <div class="text-[10.5px] text-muted-foreground">{{ s.category ? categoryLabel[s.category as 'packaging' | 'semi_finished' | 'sticker'] ?? s.category : '—' }} · {{ s.poCount }} 单</div>
                    </div>
                    <div class="text-right shrink-0">
                      <div class="text-[12px] font-mono-tnum text-foreground">{{ fmtMoney(s.totalAmount) }}</div>
                      <div class="text-[10.5px] text-muted-foreground">采购额</div>
                    </div>
                  </div>
                  <div class="mt-1.5 flex items-center gap-3 text-[10.5px] text-muted-foreground">
                    <span>交期达成 <span class="font-mono-tnum text-foreground">{{ fmtPct(s.onTimeRate) }}</span></span>
                    <span>质量合格 <span class="font-mono-tnum text-foreground">{{ fmtPct(s.qualityRate) }}</span></span>
                    <span :class="s.exceptionCount > 0 ? 'text-[var(--danger)] font-medium' : ''">异常 {{ s.exceptionCount }} 次</span>
                  </div>
                </div>
              </div>
            </div>

            <!-- 三单匹配 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
              <div class="flex items-center justify-between mb-3">
                <h2 class="text-[13px] font-semibold text-foreground flex items-center gap-1.5">
                  <component :is="view.matching.ok ? CheckCircle2 : AlertTriangle" :size="14" :class="view.matching.ok ? 'text-[var(--success)]' : 'text-[var(--warning)]'" />
                  三单匹配（订单 · 入库 · 发票）
                </h2>
                <span class="text-[10.5px] text-muted-foreground">FIN 汇总</span>
              </div>
              <div v-if="!view.matching.ok" class="px-3 py-2 rounded-[var(--radius)] bg-[color-mix(in_oklch,var(--warning)_12%,transparent)] text-[var(--warning)] text-[11.5px]">
                三单匹配汇总暂不可用：{{ view.matching.error || 'FIN 未响应' }}（不影响工作台其他内容）
              </div>
              <template v-else>
                <div class="grid grid-cols-3 gap-2 mb-3">
                  <div class="rounded-[var(--radius)] bg-[var(--subtle)] p-2.5">
                    <div class="text-[10.5px] text-muted-foreground">待匹配</div>
                    <div class="text-[17px] font-semibold font-mono-tnum text-foreground">{{ view.matching.pending }}</div>
                  </div>
                  <div class="rounded-[var(--radius)] bg-[var(--subtle)] p-2.5">
                    <div class="text-[10.5px] text-muted-foreground">已匹配</div>
                    <div class="text-[17px] font-semibold font-mono-tnum text-[var(--success)]">{{ view.matching.matched }}</div>
                  </div>
                  <div class="rounded-[var(--radius)] bg-[var(--subtle)] p-2.5">
                    <div class="text-[10.5px] text-muted-foreground">异常</div>
                    <div class="text-[17px] font-semibold font-mono-tnum text-[var(--danger)]">{{ view.matching.exception }}</div>
                  </div>
                </div>
                <div v-if="view.matching.rows.length === 0" class="text-[11.5px] text-muted-foreground text-center py-2">暂无匹配记录</div>
                <div v-else class="space-y-1.5">
                  <div v-for="row in view.matching.rows.slice(0, 5)" :key="row.supplierInvoiceId" class="flex items-center justify-between gap-2 text-[11.5px]">
                    <div class="min-w-0">
                      <span class="font-mono-tnum text-foreground">{{ row.invoiceNo }}</span>
                      <span class="text-muted-foreground ml-1.5">{{ row.supplierName }}</span>
                    </div>
                    <div class="flex items-center gap-2 shrink-0">
                      <span class="font-mono-tnum text-foreground">{{ fmtMoney(row.totalAmount) }}</span>
                      <span :class="[
                        'inline-flex items-center px-1.5 py-0.5 rounded text-[10px] font-medium',
                        row.status === 'matched' ? 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
                          : row.status === 'exception' ? 'bg-[color-mix(in_oklch,var(--danger)_14%,transparent)] text-[var(--danger)]'
                          : 'bg-muted text-muted-foreground',
                      ]">{{ row.status }}</span>
                    </div>
                  </div>
                </div>
              </template>
            </div>

            <!-- 快捷入口 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
              <h2 class="text-[13px] font-semibold text-foreground mb-3">快捷入口</h2>
              <div class="grid grid-cols-2 gap-2">
                <button class="flex items-center justify-between gap-1 h-9 px-3 rounded-[var(--radius)] border border-border text-[12px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="router.push('/rfq')">
                  询价管理 <ArrowRight :size="12" class="text-muted-foreground" />
                </button>
                <button class="flex items-center justify-between gap-1 h-9 px-3 rounded-[var(--radius)] border border-border text-[12px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="router.push('/tooling')">
                  模具台账 <ArrowRight :size="12" class="text-muted-foreground" />
                </button>
                <button class="flex items-center justify-between gap-1 h-9 px-3 rounded-[var(--radius)] border border-border text-[12px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="router.push('/iqc')">
                  来料检验 <ArrowRight :size="12" class="text-muted-foreground" />
                </button>
                <button class="flex items-center justify-between gap-1 h-9 px-3 rounded-[var(--radius)] border border-border text-[12px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="router.push('/supplier-scorecard')">
                  供应商绩效 <ArrowRight :size="12" class="text-muted-foreground" />
                </button>
                <button class="flex items-center justify-between gap-1 h-9 px-3 rounded-[var(--radius)] border border-border text-[12px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="router.push('/purchase')">
                  采购订单 <ArrowRight :size="12" class="text-muted-foreground" />
                </button>
                <button class="flex items-center justify-between gap-1 h-9 px-3 rounded-[var(--radius)] border border-border text-[12px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="router.push('/supplier')">
                  供应商管理 <ArrowRight :size="12" class="text-muted-foreground" />
                </button>
              </div>
            </div>
          </div>
        </div>
      </template>
    </div>
  </div>
</template>
