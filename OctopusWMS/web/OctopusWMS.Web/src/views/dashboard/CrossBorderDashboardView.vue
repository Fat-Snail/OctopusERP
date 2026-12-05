<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { useRouter } from 'vue-router'
import { Ship, ShieldAlert, Layers3, Timer, Boxes } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getCrossBorderDashboard } from '@/api/stats'
import type { CrossBorderDashboardResponse } from '@/api/stats/types'
import { STOCK_TYPE_LABEL } from '@/api/cross-border-stock/types'

const router = useRouter()
const data = ref<CrossBorderDashboardResponse | null>(null)
const loading = ref(false)
const errorMsg = ref('')

async function loadData() {
  loading.value = true
  errorMsg.value = ''
  try {
    data.value = await getCrossBorderDashboard()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
    data.value = null
  } finally {
    loading.value = false
  }
}
onMounted(loadData)

const cards = [
  { label: '在途头程', key: 'headway' as const, icon: Ship, color: 'text-primary', path: '/headway' },
  { label: '清关/轨迹异常', key: 'exceptions' as const, icon: ShieldAlert, color: 'text-[var(--danger)]', path: '/customs-clearance' },
  { label: '库龄分层', key: 'age' as const, icon: Layers3, color: 'text-[var(--warning)]', path: '/inventory' },
  { label: '履约时效', key: 'fulfillment' as const, icon: Timer, color: 'text-[var(--success)]', path: '/outbound' },
  { label: '渠道库存', key: 'stock' as const, icon: Boxes, color: 'text-primary', path: '/cross-border-stock' },
]

function cardValue(key: string): string {
  const d = data.value
  if (!d) return '—'
  switch (key) {
    case 'headway': return String(d.headwayInTransit.shipments)
    case 'exceptions': return String(d.exceptions.total)
    case 'age': return String(d.inventoryAge.reduce((s, b) => s + b.skuCount, 0))
    case 'fulfillment': return String(d.fulfillment.shippedOrders)
    case 'stock': return String(d.stockOverview.length)
    default: return '—'
  }
}
</script>

<template>
  <div>
    <PageHeader title="跨境工作台" sub="在途头程 / 清关异常 / 库龄 / 履约时效 / 渠道库存一屏总览">
      <template #actions>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="loadData">刷新</button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-5">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>

      <div class="grid grid-cols-5 gap-4">
        <div v-for="card in cards" :key="card.key"
          class="bg-card border border-border rounded-[var(--radius-lg)] p-4 cursor-pointer hover:border-primary/40 transition-colors"
          @click="router.push(card.path)">
          <div class="flex items-start justify-between mb-3">
            <span class="text-[12px] text-muted-foreground">{{ card.label }}</span>
            <component :is="card.icon" :size="16" :class="card.color" />
          </div>
          <div v-if="loading" class="h-7 w-16 bg-muted rounded animate-pulse" />
          <div v-else class="text-[22px] font-semibold text-foreground font-mono-tnum">{{ cardValue(card.key) }}</div>
        </div>
      </div>

      <div v-if="data" class="grid grid-cols-2 gap-4">
        <section class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <h3 class="text-[13px] font-medium text-foreground mb-3">库龄分桶</h3>
          <div class="space-y-2">
            <div v-for="b in data.inventoryAge" :key="b.label" class="flex items-center gap-3">
              <span class="text-[12px] text-muted-foreground w-14">{{ b.label }} 天</span>
              <div class="flex-1 h-2 rounded bg-[var(--subtle)] overflow-hidden">
                <div class="h-full bg-primary" :style="{ width: (data.inventoryAge.reduce((s, x) => s + x.skuCount, 0) ? b.skuCount / data.inventoryAge.reduce((s, x) => s + x.skuCount, 0) * 100 : 0) + '%' }" />
              </div>
              <span class="text-[12px] font-mono-tnum text-foreground w-20 text-right">{{ b.skuCount }} SKU</span>
              <span class="text-[12px] font-mono-tnum text-muted-foreground w-20 text-right">{{ b.quantity }}</span>
            </div>
          </div>
          <div class="mt-4 pt-3 border-t border-border flex gap-5 text-[12px]">
            <span class="text-muted-foreground">已发运 <b class="text-foreground ml-1">{{ data.fulfillment.shippedOrders }}</b></span>
            <span class="text-muted-foreground">已妥投 <b class="text-foreground ml-1">{{ data.fulfillment.deliveredOrders }}</b></span>
            <span class="text-muted-foreground">准时 <b class="text-[var(--success)] ml-1">{{ data.fulfillment.onTimeDeliveries }}</b></span>
            <span class="text-muted-foreground">超时 <b class="text-[var(--danger)] ml-1">{{ data.fulfillment.lateDeliveries }}</b></span>
            <span class="text-muted-foreground">平均处理 <b class="text-foreground ml-1">{{ data.fulfillment.avgProcessDays }}d</b></span>
          </div>
        </section>

        <section class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <h3 class="text-[13px] font-medium text-foreground mb-3">异常概览</h3>
          <div class="grid grid-cols-2 gap-3">
            <div class="rounded-[var(--radius)] bg-[var(--subtle)] p-3">
              <div class="text-[12px] text-muted-foreground">清关异常单</div>
              <div class="text-[20px] font-semibold font-mono-tnum text-foreground">{{ data.exceptions.clearanceOpen }}</div>
              <div class="text-[11px] text-[var(--danger)]">严重 {{ data.exceptions.clearanceCritical }}</div>
            </div>
            <div class="rounded-[var(--radius)] bg-[var(--subtle)] p-3">
              <div class="text-[12px] text-muted-foreground">轨迹告警</div>
              <div class="text-[20px] font-semibold font-mono-tnum text-foreground">{{ data.exceptions.trackingAlertOpen }}</div>
              <div class="text-[11px] text-[var(--danger)]">严重 {{ data.exceptions.trackingAlertCritical }}</div>
            </div>
            <div class="rounded-[var(--radius)] bg-[var(--subtle)] p-3 col-span-2">
              <div class="text-[12px] text-muted-foreground">在途头程</div>
              <div class="text-[20px] font-semibold font-mono-tnum text-foreground">{{ data.headwayInTransit.quantity }}</div>
              <div class="text-[11px] text-muted-foreground">{{ data.headwayInTransit.shipments }} 头程 / {{ data.headwayInTransit.transferCount }} 调拨在途</div>
            </div>
          </div>
        </section>
      </div>

      <section v-if="data" class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <h3 class="text-[13px] font-medium text-foreground p-4 pb-2">渠道库存概览</h3>
        <table class="w-full border-collapse">
          <thead>
            <tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">国家</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">仓库</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">库存属性</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">可售</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">占用</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">在途</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">合计</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="(row, idx) in data.stockOverview" :key="idx" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.countryCode }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ row.warehouseName }}</td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ STOCK_TYPE_LABEL[row.stockType] || row.stockType }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ row.availableQty }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-muted-foreground">{{ row.lockedQty }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-primary">{{ row.inTransitQty }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ row.totalQty }}</td>
            </tr>
            <tr v-if="data.stockOverview.length === 0"><td colspan="7" class="text-center py-10 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
      </section>
    </div>
  </div>
</template>
