<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'
import { PRODUCT_COST_FIELDS } from '@/lib/finFilterFields'
import { ref, onMounted } from 'vue'
import { getProductCosts, getCostComponents, recalculateCosts, type ProductCost, type CostComponent } from '@/api'
import { useFinPermsStore } from '@/store/modules/finPerms'

const perms = useFinPermsStore()
const costs = ref<ProductCost[]>([])

const { filteredRows: filteredCosts, ...filter } = useLocalCustomFilter({ rows: costs, fields: PRODUCT_COST_FIELDS, pageKey: 'fin-costs', tabPath: '/cost' })
const loading = ref(false)
const recalculating = ref(false)
const expandedCostId = ref<number | null>(null)
const components = ref<CostComponent[]>([])
const message = ref('')

function money(n: number) {
  return '¥' + (n ?? 0).toLocaleString('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}
function pct(n: number) {
  return (n ?? 0).toFixed(1) + '%'
}
function elementLabel(e: string) {
  return e === 'material' ? '直接材料' : e === 'labor' ? '直接人工' : e === 'overhead' ? '制造费用' : e
}

async function load() {
  loading.value = true
  try { costs.value = await getProductCosts() } catch { costs.value = [] } finally { loading.value = false }
}

async function toggle(c: ProductCost) {
  if (expandedCostId.value === c.costId) {
    expandedCostId.value = null
    components.value = []
    return
  }
  expandedCostId.value = c.costId
  try { components.value = await getCostComponents(c.costId) } catch { components.value = [] }
}

async function recalc() {
  recalculating.value = true
  message.value = ''
  try {
    const res = await recalculateCosts()
    message.value = `已重算 ${res.updated} 款产品成本`
    await load()
  } catch (e) {
    message.value = e instanceof Error ? e.message : '重算失败'
  } finally {
    recalculating.value = false
  }
}

onMounted(async () => {
  if (!perms.loaded) await perms.fetchPerms()
  await load()
})
</script>

<template>
  <div class="p-5 space-y-5">
    <div class="flex items-center gap-3">
      <h1 class="text-[18px] font-semibold text-foreground">成本核算</h1>
      <span class="text-[12px] text-muted-foreground">产品标准成本 = 直接材料 + 直接人工 + 制造费用</span>
      <button v-if="perms.hasPerm('fin:cost:manage')"
              class="ml-auto h-8 px-3 border border-border rounded bg-card text-[12px] cursor-pointer disabled:opacity-50"
              :disabled="recalculating" @click="recalc">
        {{ recalculating ? '重算中…' : '按 BOM 重算' }}
      </button>
    </div>

    <CustomFilterBar :filter="filter" :fields="PRODUCT_COST_FIELDS" :count-matches="filter.countMatches" />
    <div v-if="message" class="text-[12px] text-muted-foreground">{{ message }}</div>

    <div v-if="loading" class="text-[12px] text-muted-foreground">加载中…</div>
    <div v-else-if="!filteredCosts.length" class="rounded-[var(--radius-lg)] border border-dashed border-border p-10 text-center">
      <p class="text-[14px] font-medium text-foreground">暂无成本数据</p>
      <p class="mt-1.5 text-[12px] text-muted-foreground">成本对象与产品成本由种子落地，或你没有成本查询权限。</p>
    </div>
    <div v-else class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
      <table class="w-full text-[12px]">
        <thead>
          <tr class="text-muted-foreground border-b border-border">
            <th class="text-left py-2 px-3">型号</th>
            <th class="text-left py-2 px-3">产品</th>
            <th class="text-left py-2 px-3">版本</th>
            <th class="text-right py-2 px-3">直接材料</th>
            <th class="text-right py-2 px-3">直接人工</th>
            <th class="text-right py-2 px-3">制造费用</th>
            <th class="text-right py-2 px-3">标准成本</th>
            <th class="text-right py-2 px-3">售价</th>
            <th class="text-right py-2 px-3">毛利率</th>
            <th class="text-right py-2 px-3">明细</th>
          </tr>
        </thead>
        <tbody>
          <template v-for="c in filteredCosts" :key="c.costId">
            <tr class="border-b border-border/50">
              <td class="py-2 px-3 text-foreground font-mono-tnum">{{ c.objectCode }}</td>
              <td class="py-2 px-3 text-foreground">{{ c.objectName }}</td>
              <td class="py-2 px-3 text-muted-foreground">{{ c.version }}</td>
              <td class="py-2 px-3 text-right font-mono-tnum text-foreground">{{ money(c.materialCost) }}</td>
              <td class="py-2 px-3 text-right font-mono-tnum text-foreground">{{ money(c.laborCost) }}</td>
              <td class="py-2 px-3 text-right font-mono-tnum text-foreground">{{ money(c.overheadCost) }}</td>
              <td class="py-2 px-3 text-right font-mono-tnum font-semibold text-foreground">{{ money(c.totalCost) }}</td>
              <td class="py-2 px-3 text-right font-mono-tnum text-foreground">{{ money(c.price) }}</td>
              <td class="py-2 px-3 text-right font-mono-tnum text-foreground">{{ pct(c.grossMargin) }}</td>
              <td class="py-2 px-3 text-right">
                <button class="text-[12px] text-[var(--primary-soft-fg)] cursor-pointer" @click="toggle(c)">
                  {{ expandedCostId === c.costId ? '收起' : '展开' }}
                </button>
              </td>
            </tr>
            <tr v-if="expandedCostId === c.costId" class="bg-[color-mix(in_oklch,var(--muted)_40%,transparent)]">
              <td colspan="10" class="px-6 py-3">
                <table class="w-full text-[12px]">
                  <thead>
                    <tr class="text-muted-foreground border-b border-border">
                      <th class="text-left py-1">成本项目</th>
                      <th class="text-left py-1">编码</th>
                      <th class="text-left py-1">名称</th>
                      <th class="text-right py-1">数量</th>
                      <th class="text-right py-1">单价</th>
                      <th class="text-right py-1">金额</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr v-for="cp in components" :key="cp.componentId" class="border-b border-border/30">
                      <td class="py-1 text-foreground">{{ elementLabel(cp.costElement) }}</td>
                      <td class="py-1 text-muted-foreground font-mono-tnum">{{ cp.refCode }}</td>
                      <td class="py-1 text-foreground">{{ cp.refName }}</td>
                      <td class="py-1 text-right font-mono-tnum text-foreground">{{ cp.quantity }}</td>
                      <td class="py-1 text-right font-mono-tnum text-foreground">{{ money(cp.unitPrice) }}</td>
                      <td class="py-1 text-right font-mono-tnum text-foreground">{{ money(cp.amount) }}</td>
                    </tr>
                  </tbody>
                </table>
              </td>
            </tr>
          </template>
        </tbody>
      </table>
    </div>
  </div>
</template>
