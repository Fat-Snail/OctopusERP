<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import PageHeader from '@/components/app/PageHeader.vue'
import DataTable from './DataTable.vue'
import { getExchangeRates, upsertExchangeRate } from '@/api/cross-border'
import type { ExchangeRate } from '@/api/cross-border/types'

const rows = ref<ExchangeRate[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-cross-border-exchangeratesview', tabPath: '/currency/rates' })
const loading = ref(false)
const errorMsg = ref('')

async function load() {
  loading.value = true; errorMsg.value = ''
  try { rows.value = await getExchangeRates() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(load)

async function addRate() {
  const code = window.prompt('目标币代码（如 USD）', '')?.trim()
  if (!code) return
  const val = window.prompt('汇率（1 基准币可兑换数量）', '7.2')
  if (!val) return
  try {
    await upsertExchangeRate({ currencyCode: code, rate: Number(val), rateDate: new Date().toISOString().slice(0, 10) })
    await load()
  } catch (e) { errorMsg.value = e instanceof Error ? e.message : '保存失败' }
}
</script>

<template>
  <div>
    <PageHeader title="多币种汇率" sub="基准币种日汇率，订单/费用双金额折算依据">
      <template #actions>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="addRate">新增汇率</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="load">刷新</button>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>
    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="py-16 text-center text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th v-for="c in [
    { key: 'rateId', label: 'ID', mono: false }, { key: 'baseCurrency', label: '基准币', mono: false },
    { key: 'currencyCode', label: '目标币', mono: false }, { key: 'rateDate', label: '日期', mono: false },
    { key: 'rate', label: '汇率', align: 'right' as const, mono: true },
    { key: 'source', label: '来源', mono: false },
  ]" :key="c.key" class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">{{ c.label }}</th>
            
          </tr></thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.rateId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td v-for="c in [
    { key: 'rateId', label: 'ID', mono: false }, { key: 'baseCurrency', label: '基准币', mono: false },
    { key: 'currencyCode', label: '目标币', mono: false }, { key: 'rateDate', label: '日期', mono: false },
    { key: 'rate', label: '汇率', align: 'right' as const, mono: true },
    { key: 'source', label: '来源', mono: false },
  ]" :key="c.key" class="px-3 py-2.5 text-[12px] text-foreground" :class="c.mono ? 'font-mono-tnum' : ''">{{ row[c.key as keyof typeof row] ?? '—' }}</td>
              
            </tr>
            <tr v-if="filteredRows.length === 0"><td :colspan="[
    { key: 'rateId', label: 'ID', mono: false }, { key: 'baseCurrency', label: '基准币', mono: false },
    { key: 'currencyCode', label: '目标币', mono: false }, { key: 'rateDate', label: '日期', mono: false },
    { key: 'rate', label: '汇率', align: 'right' as const, mono: true },
    { key: 'source', label: '来源', mono: false },
  ].length + (0)" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
