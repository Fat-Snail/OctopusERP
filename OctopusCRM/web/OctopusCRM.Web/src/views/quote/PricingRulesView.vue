<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { getPriceLists, getDiscountPolicies, getApprovalRules } from '@/api/quote'
import type { PriceList } from '@/api/quote/types'
import PageHeader from '@/components/app/PageHeader.vue'

const priceLists = ref<PriceList[]>([])
const policies = ref<Record<string, unknown>[]>([])
const rules = ref<Record<string, unknown>[]>([])
const loading = ref(false)

const pct = (v: unknown) => typeof v === 'number' ? `${(v * 100).toFixed(0)}%` : '—'

async function loadData() {
  loading.value = true
  try {
    const [pl, po, ru] = await Promise.all([getPriceLists(), getDiscountPolicies(), getApprovalRules()])
    priceLists.value = pl
    policies.value = po as Record<string, unknown>[]
    rules.value = ru as Record<string, unknown>[]
  } finally { loading.value = false }
}
onMounted(loadData)
</script>

<template>
  <div>
    <PageHeader title="定价规则" sub="价目表 · 折扣权限矩阵 · 审批路由规则（规则内自动通过，超限才进审批）" />
    <div v-if="loading" class="p-8 text-center text-[13px] text-muted-foreground">加载中...</div>
    <div v-else class="p-5 space-y-4">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="px-3 py-2.5 border-b border-border text-[13px] font-medium">价目表（{{ priceLists.length }}）</div>
        <table class="w-full border-collapse text-[12px]">
          <thead><tr class="text-[11px] text-muted-foreground bg-[var(--subtle)]">
            <th class="text-left px-3 py-2 font-medium">编码</th><th class="text-left px-2 py-2 font-medium">名称</th>
            <th class="text-left px-2 py-2 font-medium">客户类型</th><th class="text-left px-2 py-2 font-medium">等级</th>
            <th class="text-left px-2 py-2 font-medium">优先级</th><th class="text-left px-2 py-2 font-medium">版本</th>
            <th class="text-left px-2 py-2 font-medium">状态</th>
          </tr></thead>
          <tbody>
            <tr v-for="p in priceLists" :key="p.priceListId" class="border-t border-border">
              <td class="px-3 py-2 font-mono">{{ p.code }}</td><td class="px-2 py-2">{{ p.name }}</td>
              <td class="px-2 py-2">{{ p.customerType ?? '全部' }}</td><td class="px-2 py-2">{{ p.customerLevel ?? '全部' }}</td>
              <td class="px-2 py-2">{{ p.priority }}</td><td class="px-2 py-2">v{{ p.currentVersion }}</td>
              <td class="px-2 py-2">{{ p.status === 'active' ? '生效中' : '停用' }}</td>
            </tr>
            <tr v-if="priceLists.length === 0"><td colspan="7" class="text-center py-8 text-muted-foreground">暂无价目表</td></tr>
          </tbody>
        </table>
      </div>

      <div class="grid grid-cols-1 lg:grid-cols-2 gap-4">
        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div class="px-3 py-2.5 border-b border-border text-[13px] font-medium">折扣权限矩阵</div>
          <div v-for="p in policies" :key="String(p.policyId)" class="px-3 py-2 border-b border-border last:border-0 text-[11px] flex justify-between">
            <span>{{ p.role ?? '全部角色' }} · 最大折扣 {{ pct(p.maxDiscountRate) }}</span>
            <span class="text-muted-foreground">审批：{{ p.approverRole ?? '管理员' }}</span>
          </div>
          <div v-if="policies.length === 0" class="px-3 py-8 text-center text-[12px] text-muted-foreground">暂无策略</div>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div class="px-3 py-2.5 border-b border-border text-[13px] font-medium">审批路由规则</div>
          <div v-for="r in rules" :key="String(r.ruleId)" class="px-3 py-2 border-b border-border last:border-0 text-[11px] flex justify-between">
            <span>{{ r.name }} · {{ r.conditionType }} {{ r.conditionValue }}</span>
            <span class="text-muted-foreground">→ {{ r.approverValue }} {{ r.enabled ? '' : '(停用)' }}</span>
          </div>
          <div v-if="rules.length === 0" class="px-3 py-8 text-center text-[12px] text-muted-foreground">暂无规则</div>
        </div>
      </div>
      <p class="text-[11px] text-muted-foreground">规则配置由后端种子初始化，可用 <code class="px-1 bg-muted rounded">/api/pricing</code> 接口调整；每次调价自动生成价目表新版本快照。</p>
    </div>
  </div>
</template>
