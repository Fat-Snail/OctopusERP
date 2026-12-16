<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { useRouter } from 'vue-router'
import { getAccountantDashboard, type AccountantDashboard } from '@/api'

const router = useRouter()
const data = ref<AccountantDashboard | null>(null)
const loading = ref(false)

function money(n: number) {
  return '¥' + (n ?? 0).toLocaleString('zh-CN', { maximumFractionDigits: 0 })
}

const kpis = () => {
  const d = data.value
  if (!d) return []
  return [
    { label: '待过账凭证', value: String(d.draftVoucherCount), hint: money(d.draftVoucherAmount), path: '/vouchers' },
    { label: '当前期间', value: d.currentPeriodCode, hint: d.currentPeriodStatus === 'open' ? '开放中' : '已关账', path: '/periods' },
    { label: '试算平衡', value: d.isBalanced ? '平衡' : '不平', hint: `借 ${money(d.trialDebit)} / 贷 ${money(d.trialCredit)}`, path: '/reports' },
    { label: '待收款', value: money(d.arOpen), hint: `${d.arOpenCount} 张未结`, path: '/ar-ap' },
    { label: '待付款', value: money(d.apOpen), hint: `${d.apOpenCount} 张未结`, path: '/ar-ap' },
    { label: '银行未达', value: String(d.unmatchedBankCount), hint: '未匹配流水', path: '/reports' },
  ]
}

onMounted(async () => {
  loading.value = true
  try { data.value = await getAccountantDashboard() } catch { data.value = null } finally { loading.value = false }
})
</script>

<template>
  <div class="space-y-5">
    <div v-if="loading" class="text-[12px] text-muted-foreground p-5">加载中…</div>
    <div v-else-if="!data" class="p-5">
      <div class="rounded-[var(--radius-lg)] border border-dashed border-border p-10 text-center">
        <p class="text-[14px] font-medium text-foreground">暂无账务数据</p>
        <p class="mt-1.5 text-[12px] text-muted-foreground">当前期间没有凭证数据，或你没有会计看板权限。</p>
      </div>
    </div>
    <template v-else>
      <div v-if="data.alerts.length" class="bg-card border border-[var(--warning)] rounded-[var(--radius-lg)] p-4">
        <h2 class="text-[14px] font-semibold text-foreground mb-2">异常预警</h2>
        <ul class="space-y-1">
          <li v-for="(a, i) in data.alerts" :key="i" class="text-[12px] text-[var(--warning)]">· {{ a }}</li>
        </ul>
      </div>

      <div class="grid grid-cols-3 gap-4">
        <div v-for="k in kpis()" :key="k.label"
             class="bg-card border border-border rounded-[var(--radius-lg)] p-4 cursor-pointer hover:border-primary/40 transition-colors"
             @click="router.push(k.path)">
          <div class="text-[12px] text-muted-foreground">{{ k.label }}</div>
          <div class="text-[20px] font-semibold font-mono-tnum text-foreground mt-2 truncate">{{ k.value }}</div>
          <div class="text-[11px] text-muted-foreground mt-1 truncate">{{ k.hint }}</div>
        </div>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
        <h2 class="text-[14px] font-semibold text-foreground mb-3">凭证来源分布</h2>
        <div v-if="!data.bySource.length" class="text-[12px] text-muted-foreground py-4 text-center">暂无已过账凭证</div>
        <table v-else class="w-full text-[12px]">
          <thead>
            <tr class="text-muted-foreground border-b border-border">
              <th class="text-left py-2">来源</th>
              <th class="text-right py-2">笔数</th>
              <th class="text-right py-2">金额</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="s in data.bySource" :key="s.source" class="border-b border-border/50">
              <td class="py-2 text-foreground">{{ s.source }}</td>
              <td class="py-2 text-right font-mono-tnum text-foreground">{{ s.count }}</td>
              <td class="py-2 text-right font-mono-tnum text-foreground">{{ money(s.amount) }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </template>
  </div>
</template>
