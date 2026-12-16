<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { getCeoDashboard, type CeoDashboard, type DimRankRow } from '@/api'

const data = ref<CeoDashboard | null>(null)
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
    { label: '营业收入', value: money(d.revenue), hint: '科目 6001 已过账贷方' },
    { label: '营业成本', value: money(d.cogs), hint: '科目 6401 已过账借方' },
    { label: '毛利', value: money(d.grossProfit), hint: `毛利率 ${pct(d.grossMargin)}` },
    { label: '净利润', value: money(d.netProfit), hint: '利润表口径' },
    { label: '现金余额', value: money(d.cash), hint: '1001 + 1002' },
    { label: '应收未收', value: money(d.arOpen), hint: d.arOverdueCount > 0 ? `${d.arOverdueCount} 张逾期` : '无逾期' },
    { label: '应付未付', value: money(d.apOpen), hint: '未结应付发票' },
  ]
}

const ranks = (): { title: string; rows: DimRankRow[] }[] => {
  const d = data.value
  if (!d) return []
  return [
    { title: '按渠道', rows: d.byChannel },
    { title: '按产品', rows: d.byProduct },
    { title: '按客户', rows: d.byCustomer },
    { title: '按业务员', rows: d.bySalesRep },
  ]
}

onMounted(async () => {
  loading.value = true
  try { data.value = await getCeoDashboard() } catch { data.value = null } finally { loading.value = false }
})
</script>

<template>
  <div class="space-y-5">
    <div v-if="loading" class="text-[12px] text-muted-foreground p-5">加载中…</div>
    <div v-else-if="!data" class="p-5">
      <div class="rounded-[var(--radius-lg)] border border-dashed border-border p-10 text-center">
        <p class="text-[14px] font-medium text-foreground">暂无经营数据</p>
        <p class="mt-1.5 text-[12px] text-muted-foreground">当前期间没有已过账凭证，或你没有总裁看板权限。</p>
      </div>
    </div>
    <template v-else>
      <div class="grid grid-cols-4 gap-4">
        <div v-for="k in kpis()" :key="k.label" class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <div class="text-[12px] text-muted-foreground">{{ k.label }}</div>
          <div class="text-[20px] font-semibold font-mono-tnum text-foreground mt-2 truncate">{{ k.value }}</div>
          <div class="text-[11px] text-muted-foreground mt-1 truncate">{{ k.hint }}</div>
        </div>
      </div>

      <div v-if="data.trend.length" class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
        <h2 class="text-[14px] font-semibold text-foreground mb-3">收入与毛利趋势</h2>
        <table class="w-full text-[12px]">
          <thead>
            <tr class="text-muted-foreground border-b border-border">
              <th class="text-left py-2">期间</th>
              <th class="text-right py-2">收入</th>
              <th class="text-right py-2">成本</th>
              <th class="text-right py-2">毛利</th>
              <th class="text-right py-2">毛利率</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="t in data.trend" :key="t.periodCode" class="border-b border-border/50">
              <td class="py-2 text-foreground">{{ t.periodCode }}</td>
              <td class="py-2 text-right font-mono-tnum text-foreground">{{ money(t.revenue) }}</td>
              <td class="py-2 text-right font-mono-tnum text-foreground">{{ money(t.cogs) }}</td>
              <td class="py-2 text-right font-mono-tnum text-foreground">{{ money(t.grossProfit) }}</td>
              <td class="py-2 text-right font-mono-tnum text-foreground">{{ pct(t.grossMargin) }}</td>
            </tr>
          </tbody>
        </table>
      </div>

      <div class="grid grid-cols-2 gap-4">
        <div v-for="r in ranks()" :key="r.title" class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <h2 class="text-[14px] font-semibold text-foreground mb-3">{{ r.title }}</h2>
          <div v-if="!r.rows.length" class="text-[12px] text-muted-foreground py-4 text-center">暂无维度数据</div>
          <table v-else class="w-full text-[12px]">
            <thead>
              <tr class="text-muted-foreground border-b border-border">
                <th class="text-left py-2">名称</th>
                <th class="text-right py-2">收入</th>
                <th class="text-right py-2">毛利</th>
                <th class="text-right py-2">毛利率</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="row in r.rows" :key="`${r.title}-${row.dimensionId ?? 'null'}`" class="border-b border-border/50">
                <td class="py-2 text-foreground truncate max-w-[160px]">{{ row.label }}</td>
                <td class="py-2 text-right font-mono-tnum text-foreground">{{ money(row.revenue) }}</td>
                <td class="py-2 text-right font-mono-tnum text-foreground">{{ money(row.grossProfit) }}</td>
                <td class="py-2 text-right font-mono-tnum text-foreground">{{ pct(row.grossMargin) }}</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </template>
  </div>
</template>
