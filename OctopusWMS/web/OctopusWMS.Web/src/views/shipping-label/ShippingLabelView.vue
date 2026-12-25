<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { Search, X } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getLabels, advanceTracking } from '@/api/shipping-label'
import type { ShippingLabel } from '@/api/shipping-label/types'

const rows = ref<ShippingLabel[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-shipping-label-shippinglabelview', tabPath: '/shipping-labels' })
const total = ref(0)
const loading = ref(false)
const errorMsg = ref('')
const statusFilter = ref('')

async function loadData() {
  loading.value = true
  errorMsg.value = ''
  try {
    const r = await getLabels(statusFilter.value || undefined)
    rows.value = r.rows
    total.value = r.total
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
    rows.value = []
  } finally { loading.value = false }
}

async function deliver(label: ShippingLabel) {
  try {
    await advanceTracking(label.labelId, 'delivered')
    await loadData()
  } catch (e) { errorMsg.value = e instanceof Error ? e.message : '轨迹更新失败' }
}

onMounted(loadData)
</script>

<template>
  <div>
    <PageHeader title="国际面单" :sub="`共 ${total} 张 / 仿真物流商面单与轨迹`" />
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>
    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="flex items-center justify-between rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">
        <span>{{ errorMsg }}</span>
        <button class="cursor-pointer border-0 bg-transparent text-destructive" @click="errorMsg = ''"><X :size="13" /></button>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex flex-wrap items-center gap-2">
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground" />
          <input v-model="statusFilter" placeholder="状态 (in_transit/delivered)" class="h-[var(--row-h)] w-56 pl-8 pr-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" @keyup.enter="loadData" />
        </div>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="loadData">搜索</button>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="flex items-center justify-center py-16 text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">面单号</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">出库单</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">物流商</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">Tracking</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">目的国</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">状态</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="l in filteredRows" :key="l.labelId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[11px] font-mono text-foreground">{{ l.labelNo }}</td>
              <td class="px-3 py-2.5 text-[11px] text-muted-foreground">{{ l.outboundCode }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ l.carrier }}</td>
              <td class="px-3 py-2.5 text-[11px] font-mono text-primary">{{ l.trackingNo }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ l.destinationCountry }}</td>
              <td class="px-3 py-2.5 text-[12px]">{{ l.status }}</td>
              <td class="px-3 py-2.5">
                <button v-if="l.status !== 'delivered'" class="h-7 px-2 rounded-[var(--radius)] border border-border bg-card text-[11px] text-foreground cursor-pointer" @click="deliver(l)">标记签收</button>
                <span v-else class="text-[11px] text-muted-foreground">已签收</span>
              </td>
            </tr>
            <tr v-if="rows.length === 0"><td colspan="7" class="text-center py-12 text-[13px] text-muted-foreground">暂无面单</td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
