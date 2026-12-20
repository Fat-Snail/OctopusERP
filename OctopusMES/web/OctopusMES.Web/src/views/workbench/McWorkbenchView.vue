<script setup lang="ts">
import { ref, onMounted, computed } from 'vue'
import { useRouter } from 'vue-router'
import {
  RefreshCw, Factory, ClipboardList, Truck, AlertTriangle, Clock, ArrowRight, PackageSearch, ShieldAlert,
} from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getMcWorkbench } from '@/api/workbench'
import type { McWorkbenchView } from '@/api/workbench/types'
import { fmtDate, fmtMoney, fmtQty, fmtTime, messageOf } from '@/utils/format'

const router = useRouter()
const view = ref<McWorkbenchView | null>(null)
const loading = ref(false)
const error = ref('')

async function load() {
  loading.value = true
  error.value = ''
  try {
    view.value = await getMcWorkbench()
  } catch (e) {
    error.value = messageOf(e)
  } finally {
    loading.value = false
  }
}

onMounted(load)

const prStatusLabel: Record<string, string> = {
  draft: '草稿',
  submitted: '已提交',
  approved: '已批准',
  converted: '已转采购单',
  rejected: '已驳回',
  cancelled: '已取消',
}

const poStatusLabel: Record<string, string> = {
  draft: '草稿',
  submitted: '待审批',
  approved: '已批准',
  rejected: '已驳回',
  completed: '已完成',
  closed: '已关闭',
}

const statCards = computed(() => {
  const v = view.value
  return [
    { label: 'MRP 采购缺口', value: v?.mrp.buy.length ?? 0, sub: v?.mrp.runCode || '暂无 MRP 快照', icon: PackageSearch, cls: 'bg-[color-mix(in_oklch,var(--warning)_14%,transparent)] text-[var(--warning)]', path: '/mrp' },
    { label: '待处理采购申请', value: (v?.draftRequisitions ?? 0) + (v?.submittedRequisitions ?? 0) + (v?.approvedRequisitions ?? 0), sub: `草稿 ${v?.draftRequisitions ?? 0} · 已提交 ${v?.submittedRequisitions ?? 0} · 已批 ${v?.approvedRequisitions ?? 0}`, icon: ClipboardList, cls: 'bg-primary-soft text-[var(--primary-soft-fg)]', path: '/mrp' },
    { label: '在途采购单', value: v?.inTransit.length ?? 0, sub: '未关闭的采购订单', icon: Truck, cls: 'bg-[color-mix(in_oklch,var(--info)_14%,transparent)] text-[var(--info)]', path: '/purchase' },
    { label: '待完工工单', value: v?.pendingWorkOrders ?? 0, sub: '已排产 / 进行中 / 已下达', icon: Factory, cls: 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]', path: '/workorder' },
  ]
})
</script>

<template>
  <div>
    <PageHeader
      title="MC 物控工作台"
      :sub="view ? `MRP 采购缺口 · 采购申请待办 · 缺料预警 · 在途采购 · 逾期里程碑（${fmtTime(view.generatedAt)} 更新）` : 'MRP 采购缺口 · 采购申请待办 · 缺料预警 · 在途采购'"
    >
      <template #actions>
        <button class="flex items-center gap-1.5 h-8 px-3 border border-input rounded-[var(--radius)] text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" :disabled="loading" @click="load">
          <RefreshCw :size="13" :class="loading ? 'animate-spin' : ''" />刷新
        </button>
        <button class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0" @click="router.push('/mrp')">
          <PackageSearch :size="13" />MRP 供需计划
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
        <!-- 汇总卡片 -->
        <div class="grid grid-cols-4 gap-3">
          <div
            v-for="c in statCards"
            :key="c.label"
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
            <div class="text-[10.5px] text-muted-foreground mt-1 truncate">{{ c.sub }}</div>
          </div>
        </div>

        <div class="grid grid-cols-3 gap-4 items-start">
          <!-- 左：MRP 缺口 + 缺料预警 -->
          <div class="col-span-2 space-y-4">
            <!-- MRP 采购缺口 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
              <div class="px-4 py-2.5 border-b border-border flex items-center justify-between">
                <h2 class="text-[13px] font-semibold text-foreground flex items-center gap-1.5">
                  <PackageSearch :size="14" class="text-muted-foreground" />
                  MRP 采购缺口（buy 建议）
                </h2>
                <div class="flex items-center gap-3 text-[11px] text-muted-foreground">
                  <span v-if="view.mrp.runCode">快照 {{ view.mrp.runCode }} · {{ fmtTime(view.mrp.asOf) }} · 共 {{ view.mrp.totalSuggestions }} 条建议</span>
                  <button class="text-primary hover:underline cursor-pointer border-0 bg-transparent text-[11px]" @click="router.push('/mrp')">前往 MRP →</button>
                </div>
              </div>
              <div v-if="view.mrp.warnings.length > 0" class="px-4 pt-3">
                <div v-for="(w, i) in view.mrp.warnings" :key="i" class="flex items-start gap-1.5 text-[11.5px] text-[var(--warning)] mb-1">
                  <AlertTriangle :size="12" class="mt-0.5 shrink-0" />{{ w }}
                </div>
              </div>
              <div v-if="view.mrp.buy.length === 0" class="px-4 py-6 text-center text-[12px] text-muted-foreground">
                暂无 MRP 快照。请到「MRP 供需计划」执行运算生成采购缺口。
              </div>
              <table v-else class="w-full border-collapse">
                <thead>
                  <tr class="bg-[var(--subtle)] border-b border-border">
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">物料编码</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">物料名称</th>
                    <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium">建议采购量</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">缺口原因</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="(s, i) in view.mrp.buy" :key="`${s.itemCode}-${i}`" class="border-b border-border last:border-0">
                    <td class="px-3 py-2 text-[12px] font-mono-tnum text-muted-foreground">{{ s.itemCode }}</td>
                    <td class="px-3 py-2 text-[12px] text-foreground">{{ s.itemName }}</td>
                    <td class="px-3 py-2 text-[12px] text-right font-mono-tnum font-medium text-foreground">{{ fmtQty(s.netQty) }} {{ s.unit || '' }}</td>
                    <td class="px-3 py-2 text-[11.5px] text-muted-foreground">{{ s.reason || '—' }}</td>
                  </tr>
                </tbody>
              </table>
            </div>

            <!-- 缺料/临期预警 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
              <div class="px-4 py-2.5 border-b border-border flex items-center justify-between">
                <h2 class="text-[13px] font-semibold text-foreground flex items-center gap-1.5"><ShieldAlert :size="14" class="text-[var(--danger)]" />缺料 / 临期预警（未转单的采购申请，需求日期 ≤ 7 天）</h2>
                <span class="text-[11px] text-muted-foreground">{{ view.requisitionRisks.length }} 条</span>
              </div>
              <div v-if="view.requisitionRisks.length === 0" class="px-4 py-6 text-center text-[12px] text-muted-foreground">暂无临期缺料风险</div>
              <table v-else class="w-full border-collapse">
                <thead>
                  <tr class="bg-[var(--subtle)] border-b border-border">
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">采购申请</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">物料</th>
                    <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium">申请数量</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">需求日期</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">预警</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="r in view.requisitionRisks" :key="`${r.requisitionId}-${r.materialCode}`" class="border-b border-border last:border-0">
                    <td class="px-3 py-2 text-[12px] font-mono-tnum text-foreground">{{ r.requisitionCode }}</td>
                    <td class="px-3 py-2">
                      <div class="text-[12px] text-foreground">{{ r.materialName }}</div>
                      <div class="text-[10.5px] font-mono-tnum text-muted-foreground">{{ r.materialCode }}</div>
                    </td>
                    <td class="px-3 py-2 text-[12px] text-right font-mono-tnum text-foreground">{{ fmtQty(r.quantity) }}</td>
                    <td class="px-3 py-2 text-[12px] font-mono-tnum text-muted-foreground">{{ fmtDate(r.requiredDate) }}</td>
                    <td class="px-3 py-2">
                      <span v-if="r.overdue" class="inline-flex items-center px-2 py-0.5 rounded-full text-[10.5px] font-medium bg-[color-mix(in_oklch,var(--danger)_14%,transparent)] text-[var(--danger)]">已逾期 {{ Math.abs(r.daysLeft) }} 天</span>
                      <span v-else class="inline-flex items-center px-2 py-0.5 rounded-full text-[10.5px] font-medium bg-[color-mix(in_oklch,var(--warning)_14%,transparent)] text-[var(--warning)]">剩余 {{ r.daysLeft }} 天</span>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>

            <!-- 采购申请列表 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
              <div class="px-4 py-2.5 border-b border-border flex items-center justify-between">
                <h2 class="text-[13px] font-semibold text-foreground flex items-center gap-1.5"><ClipboardList :size="14" class="text-muted-foreground" />采购申请（PR）</h2>
                <span class="text-[11px] text-muted-foreground">共 {{ view.requisitions.length }} 张 · 草稿 {{ view.draftRequisitions }} / 已提交 {{ view.submittedRequisitions }} / 已批准 {{ view.approvedRequisitions }}</span>
              </div>
              <div v-if="view.requisitions.length === 0" class="px-4 py-6 text-center text-[12px] text-muted-foreground">暂无采购申请</div>
              <table v-else class="w-full border-collapse">
                <thead>
                  <tr class="bg-[var(--subtle)] border-b border-border">
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">申请单号</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">状态</th>
                    <th class="text-center text-[11px] text-muted-foreground px-3 py-2 font-medium">明细行</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">申请时间</th>
                    <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">备注</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="p in view.requisitions" :key="p.requisitionId" class="border-b border-border last:border-0">
                    <td class="px-3 py-2 text-[12px] font-mono-tnum text-foreground">{{ p.requisitionCode }}</td>
                    <td class="px-3 py-2 text-[12px] text-muted-foreground">{{ prStatusLabel[p.status] || p.status }}</td>
                    <td class="px-3 py-2 text-[12px] text-center font-mono-tnum text-foreground">{{ p.itemCount }}</td>
                    <td class="px-3 py-2 text-[12px] font-mono-tnum text-muted-foreground">{{ fmtTime(p.requestedAt) }}</td>
                    <td class="px-3 py-2 text-[11.5px] text-muted-foreground">{{ p.remark || '—' }}</td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>

          <!-- 右：在途采购、逾期里程碑、快捷入口 -->
          <div class="space-y-4">
            <!-- 在途采购单 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
              <div class="px-4 py-2.5 border-b border-border flex items-center justify-between">
                <h2 class="text-[13px] font-semibold text-foreground flex items-center gap-1.5"><Truck :size="14" class="text-muted-foreground" />在途采购单</h2>
                <button class="text-[11px] text-primary hover:underline cursor-pointer border-0 bg-transparent" @click="router.push('/purchase')">全部采购 →</button>
              </div>
              <div v-if="view.inTransit.length === 0" class="px-4 py-6 text-center text-[12px] text-muted-foreground">暂无在途采购单</div>
              <div v-else class="divide-y divide-border max-h-[420px] overflow-y-auto">
                <div
                  v-for="p in view.inTransit"
                  :key="p.purchaseId"
                  class="px-4 py-2.5 hover:bg-[var(--subtle)] cursor-pointer"
                  @click="router.push('/purchase')"
                >
                  <div class="flex items-center justify-between gap-2">
                    <span class="text-[12px] font-mono-tnum text-foreground font-medium">{{ p.purchaseCode }}</span>
                    <span class="text-[11px] font-mono-tnum text-foreground">{{ fmtMoney(p.totalAmount) }}</span>
                  </div>
                  <div class="mt-1 flex items-center justify-between gap-2 text-[11px] text-muted-foreground">
                    <span class="truncate">{{ p.supplierName }} · {{ p.itemCount }} 行</span>
                    <span class="shrink-0">{{ poStatusLabel[p.status] || p.status }} · {{ fmtDate(p.expectedDelivery) }}</span>
                  </div>
                </div>
              </div>
            </div>

            <!-- 逾期里程碑 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
              <div class="px-4 py-2.5 border-b border-border flex items-center justify-between">
                <h2 class="text-[13px] font-semibold text-foreground flex items-center gap-1.5"><Clock :size="14" class="text-[var(--warning)]" />逾期里程碑 / 开模风险</h2>
                <span class="text-[11px] text-muted-foreground">{{ view.overdueMilestones.length }} 条</span>
              </div>
              <div v-if="view.overdueMilestones.length === 0" class="px-4 py-6 text-center text-[12px] text-muted-foreground">暂无逾期里程碑</div>
              <div v-else class="divide-y divide-border max-h-[320px] overflow-y-auto">
                <div v-for="m in view.overdueMilestones" :key="m.milestoneId" class="px-4 py-2.5">
                  <div class="flex items-center justify-between gap-2">
                    <span class="text-[12px] text-foreground font-medium">{{ m.sequence }}. {{ m.name }}</span>
                    <span class="inline-flex items-center px-1.5 py-0.5 rounded text-[10px] font-medium bg-[color-mix(in_oklch,var(--danger)_14%,transparent)] text-[var(--danger)]">已逾期</span>
                  </div>
                  <div class="mt-0.5 text-[11px] text-muted-foreground">
                    {{ m.purchaseCode || `PO#${m.purchaseId}` }} · {{ m.supplierName || '—' }} · 计划 {{ fmtDate(m.plannedDate) }}
                  </div>
                </div>
              </div>
            </div>

            <!-- 快捷入口 -->
            <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
              <h2 class="text-[13px] font-semibold text-foreground mb-3">快捷入口</h2>
              <div class="grid grid-cols-2 gap-2">
                <button class="flex items-center justify-between gap-1 h-9 px-3 rounded-[var(--radius)] border border-border text-[12px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="router.push('/mrp')">
                  MRP 供需计划 <ArrowRight :size="12" class="text-muted-foreground" />
                </button>
                <button class="flex items-center justify-between gap-1 h-9 px-3 rounded-[var(--radius)] border border-border text-[12px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="router.push('/purchase')">
                  采购订单 <ArrowRight :size="12" class="text-muted-foreground" />
                </button>
                <button class="flex items-center justify-between gap-1 h-9 px-3 rounded-[var(--radius)] border border-border text-[12px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="router.push('/rfq')">
                  询价管理 <ArrowRight :size="12" class="text-muted-foreground" />
                </button>
                <button class="flex items-center justify-between gap-1 h-9 px-3 rounded-[var(--radius)] border border-border text-[12px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="router.push('/workorder')">
                  工单管理 <ArrowRight :size="12" class="text-muted-foreground" />
                </button>
                <button class="flex items-center justify-between gap-1 h-9 px-3 rounded-[var(--radius)] border border-border text-[12px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="router.push('/tooling')">
                  模具台账 <ArrowRight :size="12" class="text-muted-foreground" />
                </button>
                <button class="flex items-center justify-between gap-1 h-9 px-3 rounded-[var(--radius)] border border-border text-[12px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="router.push('/iqc')">
                  来料检验 <ArrowRight :size="12" class="text-muted-foreground" />
                </button>
              </div>
            </div>
          </div>
        </div>
      </template>
    </div>
  </div>
</template>
