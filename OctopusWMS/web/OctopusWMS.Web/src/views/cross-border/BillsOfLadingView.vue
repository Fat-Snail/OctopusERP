<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import PageHeader from '@/components/app/PageHeader.vue'
import DataTable from './DataTable.vue'
import { getBillsOfLading } from '@/api/cross-border'
import type { BillOfLading } from '@/api/cross-border/types'

const rows = ref<BillOfLading[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-cross-border-billsofladingview', tabPath: '/packing/bills' })
const loading = ref(false)
const errorMsg = ref('')

async function load() {
  loading.value = true; errorMsg.value = ''
  try { rows.value = await getBillsOfLading() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(load)

</script>

<template>
  <div>
    <PageHeader title="提单" sub="MBL / HBL / AWB 海运空运提单管理">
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
    { key: 'billId', label: 'ID', mono: false }, { key: 'blNo', label: '提单号', mono: true },
    { key: 'blType', label: '类型', mono: false }, { key: 'carrier', label: '承运商', mono: false },
    { key: 'shipper', label: '发货人', mono: false }, { key: 'consignee', label: '收货人', mono: false },
    { key: 'issueAt', label: '签发日期', mono: false }, { key: 'status', label: '状态', mono: false },
  ]" :key="c.key" class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">{{ c.label }}</th>
            
          </tr></thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.billId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td v-for="c in [
    { key: 'billId', label: 'ID', mono: false }, { key: 'blNo', label: '提单号', mono: true },
    { key: 'blType', label: '类型', mono: false }, { key: 'carrier', label: '承运商', mono: false },
    { key: 'shipper', label: '发货人', mono: false }, { key: 'consignee', label: '收货人', mono: false },
    { key: 'issueAt', label: '签发日期', mono: false }, { key: 'status', label: '状态', mono: false },
  ]" :key="c.key" class="px-3 py-2.5 text-[12px] text-foreground" :class="c.mono ? 'font-mono-tnum' : ''">{{ row[c.key as keyof typeof row] ?? '—' }}</td>
              
            </tr>
            <tr v-if="filteredRows.length === 0"><td :colspan="[
    { key: 'billId', label: 'ID', mono: false }, { key: 'blNo', label: '提单号', mono: true },
    { key: 'blType', label: '类型', mono: false }, { key: 'carrier', label: '承运商', mono: false },
    { key: 'shipper', label: '发货人', mono: false }, { key: 'consignee', label: '收货人', mono: false },
    { key: 'issueAt', label: '签发日期', mono: false }, { key: 'status', label: '状态', mono: false },
  ].length + (0)" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
