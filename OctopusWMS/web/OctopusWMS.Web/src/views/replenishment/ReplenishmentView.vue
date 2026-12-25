<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { Sparkles, ArrowRightLeft } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'
import { getSuggestions, generate, toTransfer, ignoreSuggestion } from '@/api/replenishment'
import type { ReplenishmentSuggestion } from '@/api/replenishment'

// 补货建议的商品 → PLM 详情，便于核对可售/在途之外的在库 SKU 信息
const productOpen = ref(false)
const productId = ref<number | null>(null)
function openProduct(id: number | null) {
  if (!id) return
  productId.value = id
  productOpen.value = true
}

const rows = ref<ReplenishmentSuggestion[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-replenishment-replenishmentview', tabPath: '/replenishment' })
const loading = ref(false)
const errorMsg = ref('')
const leadTime = ref(14)

async function loadData() {
  loading.value = true; errorMsg.value = ''
  try { rows.value = (await getSuggestions()).rows }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败'; rows.value = [] }
  finally { loading.value = false }
}
onMounted(loadData)

async function doGenerate() {
  try { await generate(leadTime.value); await loadData() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '生成失败' }
}
async function doTransfer(row: ReplenishmentSuggestion) {
  try { await toTransfer(row.suggestionId); await loadData() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '转调拨失败' }
}
async function doIgnore(row: ReplenishmentSuggestion) {
  try { await ignoreSuggestion(row.suggestionId); await loadData() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '忽略失败' }
}
</script>

<template>
  <div>
    <PageHeader title="补货建议" sub="按日均销量 × 提前期 + 安全库存 - 可售 - 在途生成，一键转调拨">
      <template #actions>
        <div class="flex items-center gap-2">
          <span class="text-[12px] text-muted-foreground">提前期</span>
          <input v-model.number="leadTime" type="number" min="1" class="h-[var(--row-h)] w-20 px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="doGenerate"><Sparkles :size="12" class="inline mr-1" />生成建议</button>
        </div>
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
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">建议单号</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">商品 / SKU</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">源仓 → 目标仓</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">日均销量</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">可售</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">在途</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">建议补货</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">状态</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.suggestionId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.suggestionNo }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground"><button v-if="row.plmProductId" class="text-left text-primary hover:underline border-0 bg-transparent cursor-pointer p-0 text-[12px]" @click="openProduct(row.plmProductId)">{{ row.productName }}</button><span v-else>{{ row.productName }}</span> <span class="text-muted-foreground">{{ row.sku }}</span></td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ row.sourceWarehouseId }} → {{ row.targetWarehouseId }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ row.avgDailySales }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ row.availableQty }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-primary">{{ row.inTransitQty }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ row.suggestedQty }}</td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ row.status }}</td>
              <td class="px-3 py-2.5 text-right">
                <div v-if="row.status === 'draft'" class="flex justify-end gap-1">
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-primary/40 bg-card text-[11px] text-primary cursor-pointer" @click="doTransfer(row)"><ArrowRightLeft :size="11" class="inline" />转调拨</button>
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[11px] text-foreground cursor-pointer" @click="doIgnore(row)">忽略</button>
                </div>
                <span v-else class="text-[12px] text-muted-foreground">{{ row.transferId ? `调拨#${row.transferId}` : '—' }}</span>
              </td>
            </tr>
            <tr v-if="rows.length === 0"><td colspan="9" class="text-center py-12 text-[13px] text-muted-foreground">暂无建议</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <ProductDetailDrawer :open="productOpen" :product-id="productId" @close="productOpen = false" />
  </div>
</template>
