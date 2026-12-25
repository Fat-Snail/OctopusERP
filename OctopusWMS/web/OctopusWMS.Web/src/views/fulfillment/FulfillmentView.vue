<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { Search } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getRules, routeOrder, getAudits } from '@/api/fulfillment'
import type { FulfillmentRule, RouteResult, FulfillmentAudit } from '@/api/fulfillment/types'

const rules = ref<FulfillmentRule[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rules, pageKey: 'wms-fulfillment-fulfillmentview', tabPath: '/fulfillment' })
const audits = ref<FulfillmentAudit[]>([])
const result = ref<RouteResult | null>(null)
const loading = ref(false)
const errorMsg = ref('')
const orderNo = ref('')
const country = ref('DE')
const requiredQty = ref(1)

async function loadRules() {
  loading.value = true
  errorMsg.value = ''
  try {
    rules.value = await getRules()
    audits.value = (await getAudits()).rows
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
  } finally { loading.value = false }
}

async function doRoute() {
  if (!orderNo.value.trim() || !country.value.trim()) { errorMsg.value = '订单号与目的国必填'; return }
  loading.value = true
  errorMsg.value = ''
  try {
    result.value = await routeOrder({ orderNo: orderNo.value.trim(), destinationCountry: country.value.trim(), requiredQty: requiredQty.value })
    audits.value = (await getAudits(orderNo.value.trim())).rows
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '选仓失败'
  } finally { loading.value = false }
}

onMounted(loadRules)
</script>

<template>
  <div>
    <PageHeader title="履约路由" sub="CB-19 · 按目的国命中规则，候选仓加权打分选优，全程留审计" />
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>
    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
        <h3 class="text-[13px] text-foreground font-medium mb-3">选仓自测</h3>
        <div class="flex flex-wrap items-center gap-2">
          <input v-model="orderNo" placeholder="订单号" class="h-[var(--row-h)] w-44 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
          <input v-model="country" placeholder="目的国 (US/DE)" class="h-[var(--row-h)] w-36 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
          <input v-model.number="requiredQty" type="number" min="0" placeholder="需求量" class="h-[var(--row-h)] w-24 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
          <button class="h-[var(--row-h)] px-4 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" :disabled="loading" @click="doRoute">执行选仓</button>
        </div>
        <div v-if="result" class="mt-4 rounded-[var(--radius)] border border-border bg-[var(--subtle)] p-3">
          <div class="text-[12px] text-foreground">
            结果：<strong>{{ result.result }}</strong>
            <span v-if="result.ruleName"> · 命中规则 {{ result.ruleName }}</span>
            <span v-if="result.warehouseName"> · 选中仓 {{ result.warehouseName }}</span>
            <span v-if="result.reason" class="text-muted-foreground"> · {{ result.reason }}</span>
          </div>
          <table v-if="result.candidates?.length" class="w-full mt-3 text-[11px]">
            <thead><tr class="text-muted-foreground"><th class="text-left py-1">候选仓</th><th class="text-left py-1">可售</th><th class="text-left py-1">时效</th><th class="text-left py-1">运费</th><th class="text-left py-1">税费</th><th class="text-left py-1">得分</th><th class="text-left py-1">落选原因</th></tr></thead>
            <tbody>
              <tr v-for="c in result.candidates" :key="c.warehouseId" class="border-t border-border">
                <td class="py-1">{{ c.warehouseName }}</td><td class="py-1">{{ c.availableQty }}</td>
                <td class="py-1">{{ c.leadTimeDays }}天</td><td class="py-1">{{ c.shippingCost }}</td>
                <td class="py-1">{{ c.taxRate }}%</td><td class="py-1">{{ c.score }}</td>
                <td class="py-1 text-muted-foreground">{{ c.rejectReason || '—' }}</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="px-3 py-2.5 text-[13px] text-foreground font-medium border-b border-border">路由规则</div>
        <table class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">规则名</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">目的国</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">仓型</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">优先级</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">权重</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">口径覆盖 (时效天/运费/税率%)</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium">启用</th>
          </tr></thead>
          <tbody>
            <tr v-for="r in filteredRows" :key="r.ruleId" class="border-b border-border last:border-0">
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ r.ruleName }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ r.destinationCountry }}</td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ r.warehouseType }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum">{{ r.priority }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum">{{ r.weightLeadTime }} / {{ r.weightShippingCost }} / {{ r.weightTax }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum">
                <span v-if="r.leadTimeDaysOverride != null || r.shippingCostOverride != null || r.taxRateOverride != null">
                  {{ r.leadTimeDaysOverride ?? '默认' }} / {{ r.shippingCostOverride ?? '默认' }} / {{ r.taxRateOverride ?? '默认' }}
                </span>
                <span v-else class="text-muted-foreground">默认口径</span>
              </td>
              <td class="px-3 py-2.5 text-[12px]">{{ r.isActive === '1' ? '启用' : '停用' }}</td>
            </tr>
            <tr v-if="rules.length === 0"><td colspan="7" class="text-center py-10 text-[12px] text-muted-foreground">暂无规则</td></tr>
          </tbody>
        </table>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="px-3 py-2.5 text-[13px] text-foreground font-medium border-b border-border">选仓审计（最近 {{ audits.length }} 条）</div>
        <table class="w-full border-collapse">
          <tbody>
            <tr v-for="a in audits" :key="a.auditId" class="border-b border-border last:border-0 text-[11px]">
              <td class="px-3 py-2 text-foreground">{{ a.orderNo }}</td>
              <td class="px-3 py-2 text-muted-foreground">{{ a.destinationCountry }}</td>
              <td class="px-3 py-2">{{ a.ruleName || '—' }}</td>
              <td class="px-3 py-2 text-primary">{{ a.selectedWarehouseName || '—' }}</td>
              <td class="px-3 py-2">{{ a.result }}</td>
              <td class="px-3 py-2 text-muted-foreground">{{ a.reason || '—' }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
