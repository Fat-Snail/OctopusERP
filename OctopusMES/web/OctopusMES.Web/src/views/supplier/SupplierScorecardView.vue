<script setup lang="ts">
import { ref, computed, onMounted } from 'vue'
import { useRouter } from 'vue-router'
import { RefreshCw, ArrowLeft, Users, TrendingUp, ShieldCheck, AlertTriangle } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'
import { SUPPLIER_SCORECARD_FIELDS } from '@/lib/mesFilterFields'
import { getSupplierScorecard } from '@/api/supplier'
import type { SupplierScorecardRow } from '@/api/supplier/types'
import { categoryLabel } from '@/api/supplier/types'
import { fmtMoney, fmtPct, fmtQty, fmtTime, messageOf } from '@/utils/format'

const router = useRouter()
const rows = ref<SupplierScorecardRow[]>([])

const { filteredRows: filteredRows, ...filter } = useLocalCustomFilter({ rows: rows, fields: SUPPLIER_SCORECARD_FIELDS, pageKey: 'mes-scorecard', tabPath: '/supplier-scorecard' })

const loading = ref(false)
const error = ref('')
const generatedAt = ref('')
const category = ref('')
const categoryTouched = ref(false)

const categoryOptions: Array<{ value: string; label: string }> = [
  { value: '', label: '全部品类' },
  { value: 'semi_finished', label: '半成品 / 盲盒综合厂' },
  { value: 'packaging', label: '包装' },
  { value: 'sticker', label: '贴纸' },
]

async function load() {
  loading.value = true
  error.value = ''
  try {
    const res = await getSupplierScorecard(category.value || undefined)
    rows.value = res.rows
    generatedAt.value = res.generatedAt
  } catch (e) {
    error.value = messageOf(e)
    rows.value = []
  } finally {
    loading.value = false
  }
}

function onCategoryChange() {
  categoryTouched.value = true
  load()
}

onMounted(load)

function catLabel(c: string | null): string {
  if (!c) return '未分类'
  return categoryLabel[c as 'packaging' | 'semi_finished' | 'sticker'] ?? c
}

function levelLabel(level: number): string {
  return level >= 3 ? 'A' : level === 2 ? 'B' : 'C'
}

const summary = computed(() => {
  const list = rows.value
  const delivered = list.reduce((s, r) => s + r.deliveredCount, 0)
  const onTime = list.reduce((s, r) => s + r.onTimeCount, 0)
  const inspected = list.reduce((s, r) => s + r.inspectedQty, 0)
  const qualified = list.reduce((s, r) => s + r.qualifiedQty, 0)
  const exceptions = list.reduce((s, r) => s + r.exceptionCount, 0)
  const amount = list.reduce((s, r) => s + r.totalAmount, 0)
  return {
    suppliers: list.length,
    amount,
    onTimeRate: delivered > 0 ? onTime / delivered : null,
    qualityRate: inspected > 0 ? qualified / inspected : null,
    exceptions,
  }
})

function rateClass(v: number | null): string {
  if (v == null) return 'text-muted-foreground'
  if (v >= 0.95) return 'text-[var(--success)]'
  if (v >= 0.85) return 'text-[var(--warning)]'
  return 'text-[var(--danger)]'
}
</script>

<template>
  <div>
    <PageHeader title="供应商绩效" :sub="`交期达成率 · 质量合格率 · 异常次数 · 采购金额（由采购单 / 里程碑 / IQC 实时汇总${generatedAt ? ' · ' + fmtTime(generatedAt) + ' 更新' : ''}）`">
      <template #actions>
        <button class="flex items-center gap-1.5 h-8 px-3 border border-input rounded-[var(--radius)] text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" @click="router.push('/supplier')">
          <ArrowLeft :size="13" />供应商管理
        </button>
        <button class="flex items-center gap-1.5 h-8 px-3 border border-input rounded-[var(--radius)] text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" :disabled="loading" @click="load">
          <RefreshCw :size="13" :class="loading ? 'animate-spin' : ''" />刷新
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-4">
      <CustomFilterBar :filter="filter" :fields="SUPPLIER_SCORECARD_FIELDS" :count-matches="filter.countMatches" />
      <div v-if="error" class="px-3 py-2 rounded-[var(--radius)] bg-[color-mix(in_oklch,var(--danger)_12%,transparent)] text-[var(--danger)] text-[12px]">{{ error }}</div>

      <!-- 汇总卡片 -->
      <div class="grid grid-cols-4 gap-4">
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <div class="flex items-start justify-between mb-2">
            <span class="text-[12px] text-muted-foreground">有交易/检验的供应商</span>
            <div class="w-7 h-7 rounded-lg flex items-center justify-center bg-primary-soft text-[var(--primary-soft-fg)]"><Users :size="14" /></div>
          </div>
          <div class="text-[22px] font-semibold text-foreground font-mono-tnum">{{ summary.suppliers }}</div>
          <div class="text-[10.5px] text-muted-foreground mt-1">采购额合计 {{ fmtMoney(summary.amount) }}</div>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <div class="flex items-start justify-between mb-2">
            <span class="text-[12px] text-muted-foreground">整体交期达成率</span>
            <div class="w-7 h-7 rounded-lg flex items-center justify-center bg-[color-mix(in_oklch,var(--info)_14%,transparent)] text-[var(--info)]"><TrendingUp :size="14" /></div>
          </div>
          <div :class="['text-[22px] font-semibold font-mono-tnum', rateClass(summary.onTimeRate)]">{{ fmtPct(summary.onTimeRate) }}</div>
          <div class="text-[10.5px] text-muted-foreground mt-1">按里程碑全部完成的采购单统计</div>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <div class="flex items-start justify-between mb-2">
            <span class="text-[12px] text-muted-foreground">整体质量合格率</span>
            <div class="w-7 h-7 rounded-lg flex items-center justify-center bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]"><ShieldCheck :size="14" /></div>
          </div>
          <div :class="['text-[22px] font-semibold font-mono-tnum', rateClass(summary.qualityRate)]">{{ fmtPct(summary.qualityRate) }}</div>
          <div class="text-[10.5px] text-muted-foreground mt-1">合格数 / 抽检数</div>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <div class="flex items-start justify-between mb-2">
            <span class="text-[12px] text-muted-foreground">来料异常次数</span>
            <div class="w-7 h-7 rounded-lg flex items-center justify-center bg-[color-mix(in_oklch,var(--danger)_14%,transparent)] text-[var(--danger)]"><AlertTriangle :size="14" /></div>
          </div>
          <div :class="['text-[22px] font-semibold font-mono-tnum', summary.exceptions > 0 ? 'text-[var(--danger)]' : 'text-foreground']">{{ summary.exceptions }}</div>
          <div class="text-[10.5px] text-muted-foreground mt-1">处置非「接收」的 IQC 次数</div>
        </div>
      </div>

      <!-- Filter -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] px-3 py-2.5 flex items-center gap-2 flex-wrap">
        <span class="text-[12px] text-muted-foreground">供应品类</span>
        <select v-model="category" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="onCategoryChange">
          <option v-for="c in categoryOptions" :key="c.value" :value="c.value">{{ c.label }}</option>
        </select>
        <span v-if="categoryTouched" class="text-[11px] text-muted-foreground">当前筛选：{{ categoryOptions.find(c => c.value === category)?.label }}</span>
      </div>

      <!-- Table -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="flex items-center justify-center py-16 text-[13px] text-muted-foreground">加载中...</div>
        <div v-else class="overflow-x-auto">
          <table class="w-full border-collapse">
            <thead>
              <tr class="bg-[var(--subtle)] border-b border-border">
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">供应商</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">品类 / 等级</th>
                <th class="text-right text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">采购单数</th>
                <th class="text-right text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">采购金额</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">交期达成率</th>
                <th class="text-right text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">检验次数</th>
                <th class="text-right text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">抽检 / 不良</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">质量合格率</th>
                <th class="text-right text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">异常次数</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="row in filteredRows" :key="row.supplierId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)] transition-colors">
                <td class="px-3 py-2.5">
                  <div class="text-[12px] font-medium text-foreground">{{ row.supplierName }}</div>
                  <div class="text-[11px] font-mono-tnum text-muted-foreground">{{ row.supplierCode }}</div>
                </td>
                <td class="px-3 py-2.5">
                  <div class="text-[12px] text-muted-foreground">{{ catLabel(row.category) }}</div>
                  <span class="inline-flex items-center px-1.5 py-0.5 mt-0.5 rounded text-[10px] font-medium bg-muted text-foreground">{{ levelLabel(row.level) }} 级</span>
                </td>
                <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum text-foreground">{{ row.poCount }}</td>
                <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum text-foreground whitespace-nowrap">{{ fmtMoney(row.totalAmount) }}</td>
                <td class="px-3 py-2.5">
                  <div v-if="row.onTimeRate != null" class="flex items-center gap-2">
                    <div class="w-[72px] h-1.5 rounded-full bg-muted overflow-hidden">
                      <div class="h-full rounded-full bg-current" :class="rateClass(row.onTimeRate)" :style="{ width: `${Math.round((row.onTimeRate ?? 0) * 100)}%` }" />
                    </div>
                    <span :class="['text-[12px] font-mono-tnum font-medium', rateClass(row.onTimeRate)]">{{ fmtPct(row.onTimeRate) }}</span>
                    <span class="text-[10.5px] text-muted-foreground">({{ row.onTimeCount }}/{{ row.deliveredCount }})</span>
                  </div>
                  <span v-else class="text-[11.5px] text-muted-foreground">暂无已交付单</span>
                </td>
                <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum text-foreground">{{ row.inspectionCount }}</td>
                <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum whitespace-nowrap">
                  <span class="text-foreground">{{ fmtQty(row.inspectedQty) }}</span>
                  <span class="text-muted-foreground"> / </span>
                  <span :class="row.defectQty > 0 ? 'text-[var(--danger)] font-medium' : 'text-muted-foreground'">{{ fmtQty(row.defectQty) }}</span>
                </td>
                <td class="px-3 py-2.5">
                  <span v-if="row.qualityRate != null" :class="['text-[12px] font-mono-tnum font-medium', rateClass(row.qualityRate)]">{{ fmtPct(row.qualityRate) }}</span>
                  <span v-else class="text-[11.5px] text-muted-foreground">—</span>
                </td>
                <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum">
                  <span :class="row.exceptionCount > 0 ? 'text-[var(--danger)] font-medium' : 'text-muted-foreground'">{{ row.exceptionCount }}</span>
                </td>
              </tr>
              <tr v-if="filteredRows.length === 0">
                <td colspan="9" class="text-center py-12 text-[13px] text-muted-foreground">暂无供应商绩效数据</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
      <div class="text-[11px] text-muted-foreground leading-relaxed">
        口径说明：交期达成率 = 按期完成采购单 / 已交付采购单（采购单里程碑全部完成视为已交付，最后一道里程碑实际完成日 ≤ 计划日视为按期）；
        质量合格率 = 合格数 / 抽检数；异常次数 = IQC 处置非「接收」（返工 / 退货 / 补货 / 让步）的次数；采购金额 = 采购单含税总额。无采购单且无检验记录的供应商不列入。
      </div>
    </div>
  </div>
</template>
