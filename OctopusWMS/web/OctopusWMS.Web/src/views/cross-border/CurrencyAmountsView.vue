<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import PageHeader from '@/components/app/PageHeader.vue'
import DataTable from './DataTable.vue'
import { getCurrencyAmounts, postCurrencyAmount } from '@/api/cross-border'
import type { CurrencyAmount } from '@/api/cross-border/types'

const rows = ref<CurrencyAmount[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-cross-border-currencyamountsview', tabPath: '/currency/amounts' })
const loading = ref(false)
const errorMsg = ref('')

async function load() {
  loading.value = true; errorMsg.value = ''
  try { rows.value = await getCurrencyAmounts() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(load)

async function post(row: CurrencyAmount) {
  const no = window.prompt('请输入 FIN 中已过账的凭证号（需先创建并过账）', '')
  if (!no) return
  try { await postCurrencyAmount(row.amountId, no); await load() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '过账失败' }
}
</script>

<template>
  <div>
    <PageHeader title="双金额台账" sub="原币 + 本位币双金额，FIN 过账状态可追溯">
      <template #actions>
        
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
    { key: 'amountId', label: 'ID', mono: false }, { key: 'refType', label: '来源类型', mono: false },
    { key: 'refNo', label: '业务单号', mono: true }, { key: 'currencyCode', label: '原币', mono: false },
    { key: 'originalAmount', label: '原币金额', align: 'right' as const, mono: true },
    { key: 'baseAmount', label: '本位币', align: 'right' as const, mono: true },
    { key: 'rate', label: '汇率', align: 'right' as const, mono: true },
    { key: 'status', label: '状态', mono: false }, { key: 'finVoucherNo', label: 'FIN凭证', mono: true },
  ]" :key="c.key" class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">{{ c.label }}</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.amountId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td v-for="c in [
    { key: 'amountId', label: 'ID', mono: false }, { key: 'refType', label: '来源类型', mono: false },
    { key: 'refNo', label: '业务单号', mono: true }, { key: 'currencyCode', label: '原币', mono: false },
    { key: 'originalAmount', label: '原币金额', align: 'right' as const, mono: true },
    { key: 'baseAmount', label: '本位币', align: 'right' as const, mono: true },
    { key: 'rate', label: '汇率', align: 'right' as const, mono: true },
    { key: 'status', label: '状态', mono: false }, { key: 'finVoucherNo', label: 'FIN凭证', mono: true },
  ]" :key="c.key" class="px-3 py-2.5 text-[12px] text-foreground" :class="c.mono ? 'font-mono-tnum' : ''">{{ row[c.key as keyof typeof row] ?? '—' }}</td>
              <td class="px-3 py-2.5 text-right text-[12px]">
                  <button v-if="row.status === 'draft'" class="text-primary cursor-pointer border-0 bg-transparent" @click="post(row as CurrencyAmount)">过账</button>
                  <span v-else class="text-muted-foreground">已过账</span>
                </td>
            </tr>
            <tr v-if="filteredRows.length === 0"><td :colspan="[
    { key: 'amountId', label: 'ID', mono: false }, { key: 'refType', label: '来源类型', mono: false },
    { key: 'refNo', label: '业务单号', mono: true }, { key: 'currencyCode', label: '原币', mono: false },
    { key: 'originalAmount', label: '原币金额', align: 'right' as const, mono: true },
    { key: 'baseAmount', label: '本位币', align: 'right' as const, mono: true },
    { key: 'rate', label: '汇率', align: 'right' as const, mono: true },
    { key: 'status', label: '状态', mono: false }, { key: 'finVoucherNo', label: 'FIN凭证', mono: true },
  ].length + (1)" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
