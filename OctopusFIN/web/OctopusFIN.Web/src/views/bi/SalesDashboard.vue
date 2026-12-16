<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { getSalesDashboard, type SalesDashboard } from '@/api'

const data = ref<SalesDashboard | null>(null)
const loading = ref(false)

function money(n: number) {
  return '¥' + (n ?? 0).toLocaleString('zh-CN', { maximumFractionDigits: 0 })
}
function pct(n: number) {
  return (n ?? 0).toFixed(1) + '%'
}

const kpis = () => {
  const d = data.value
  if (!d) return []
  return [
    { label: '我的订单额', value: money(d.orderAmount), hint: '归属本人的收入' },
    { label: '已回款', value: money(d.received), hint: `回款率 ${pct(d.collectionRate)}` },
    { label: '未回款', value: money(d.unreceived), hint: `${d.arInvoiceCount} 张应收未结` },
    { label: '提成基数', value: money(d.commissionBase), hint: '毛利口径（收入 − 成本）' },
    { label: '客户数', value: String(d.customerCount), hint: '有成交的客户' },
  ]
}

onMounted(async () => {
  loading.value = true
  try { data.value = await getSalesDashboard() } catch { data.value = null } finally { loading.value = false }
})
</script>

<template>
  <div class="space-y-5">
    <div v-if="loading" class="text-[12px] text-muted-foreground p-5">加载中…</div>
    <div v-else-if="!data" class="p-5">
      <div class="rounded-[var(--radius-lg)] border border-dashed border-border p-10 text-center">
        <p class="text-[14px] font-medium text-foreground">暂无业绩数据</p>
        <p class="mt-1.5 text-[12px] text-muted-foreground">当前期间没有归属你的已过账收入，或你没有业务员看板权限。</p>
      </div>
    </div>
    <template v-else>
      <div class="text-[12px] text-muted-foreground">
        业务员：<span class="text-foreground font-medium">{{ data.salesRepName }}</span>
        · 仅展示归属你本人的数据（服务端强制过滤）
      </div>

      <div class="grid grid-cols-5 gap-4">
        <div v-for="k in kpis()" :key="k.label" class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <div class="text-[12px] text-muted-foreground">{{ k.label }}</div>
          <div class="text-[20px] font-semibold font-mono-tnum text-foreground mt-2 truncate">{{ k.value }}</div>
          <div class="text-[11px] text-muted-foreground mt-1 truncate">{{ k.hint }}</div>
        </div>
      </div>

      <div class="grid grid-cols-2 gap-4">
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <h2 class="text-[14px] font-semibold text-foreground mb-3">我的客户</h2>
          <div v-if="!data.customers.length" class="text-[12px] text-muted-foreground py-4 text-center">暂无成交客户</div>
          <table v-else class="w-full text-[12px]">
            <thead>
              <tr class="text-muted-foreground border-b border-border">
                <th class="text-left py-2">客户</th>
                <th class="text-right py-2">订单额</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="c in data.customers" :key="c.customerId" class="border-b border-border/50">
                <td class="py-2 text-foreground truncate max-w-[200px]">{{ c.customerName }}</td>
                <td class="py-2 text-right font-mono-tnum text-foreground">{{ money(c.orderAmount) }}</td>
              </tr>
            </tbody>
          </table>
        </div>

        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <h2 class="text-[14px] font-semibold text-foreground mb-3">产品结构</h2>
          <div v-if="!data.byProduct.length" class="text-[12px] text-muted-foreground py-4 text-center">暂无产品维度数据</div>
          <table v-else class="w-full text-[12px]">
            <thead>
              <tr class="text-muted-foreground border-b border-border">
                <th class="text-left py-2">产品</th>
                <th class="text-right py-2">收入</th>
                <th class="text-right py-2">毛利</th>
                <th class="text-right py-2">毛利率</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="p in data.byProduct" :key="p.dimensionId ?? 'null'" class="border-b border-border/50">
                <td class="py-2 text-foreground truncate max-w-[160px]">{{ p.label }}</td>
                <td class="py-2 text-right font-mono-tnum text-foreground">{{ money(p.revenue) }}</td>
                <td class="py-2 text-right font-mono-tnum text-foreground">{{ money(p.grossProfit) }}</td>
                <td class="py-2 text-right font-mono-tnum text-foreground">{{ pct(p.grossMargin) }}</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </template>
  </div>
</template>
