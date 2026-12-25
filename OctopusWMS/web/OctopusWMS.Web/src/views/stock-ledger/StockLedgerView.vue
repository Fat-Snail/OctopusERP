<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { Search, X } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'
import { getStockLedger, getStockTypes } from '@/api/stock-ledger'
import type { LedgerRow } from '@/api/stock-ledger/types'
import { STOCK_TYPE_LABEL, STOCK_STATUS_LABEL, CUSTOMS_STATUS_LABEL, CHANGE_TYPE_LABEL } from '@/api/stock-ledger/types'

/** 阶段 3.2：台账双维度展示文案；缺字段的旧数据回退单值标签。 */
function dimensionText(row: LedgerRow): string {
  const quality = row.stockStatus ? STOCK_STATUS_LABEL[row.stockStatus] ?? row.stockStatus : null
  const customs = row.customsStatus && row.customsStatus !== 'none'
    ? CUSTOMS_STATUS_LABEL[row.customsStatus] ?? row.customsStatus : null
  if (quality && customs) return `${quality} · ${customs}`
  return STOCK_TYPE_LABEL[row.stockType] || row.stockType
}

// 流水里的商品名 → PLM 详情，可核对 SKU 库存与条码
const productOpen = ref(false)
const productId = ref<number | null>(null)
function openProduct(id: number | null) {
  if (!id) return
  productId.value = id
  productOpen.value = true
}

const rows = ref<LedgerRow[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-stock-ledger-stockledgerview', tabPath: '/stock-ledger' })
const total = ref(0)
const loading = ref(false)
const errorMsg = ref('')
const stockTypes = ref<string[]>([])
const stockTypeFilter = ref('')
const refNo = ref('')
const warehouseId = ref<number | null>(null)

async function loadData() {
  loading.value = true
  errorMsg.value = ''
  try {
    const result = await getStockLedger({
      stockType: stockTypeFilter.value || undefined,
      refNo: refNo.value || undefined,
      warehouseId: warehouseId.value ?? undefined,
    })
    rows.value = result.rows
    total.value = result.total
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
    rows.value = []
  } finally {
    loading.value = false
  }
}

onMounted(async () => {
  try { stockTypes.value = await getStockTypes() } catch { /* 降级 */ }
  await loadData()
})

function reset() { stockTypeFilter.value = ''; refNo.value = ''; warehouseId.value = null; loadData() }
</script>

<template>
  <div>
    <PageHeader title="库存流水账" :sub="`共 ${total} 笔 / 保税与完税逐笔可追溯`" />
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>
    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="flex items-center justify-between rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">
        <span>{{ errorMsg }}</span>
        <button class="cursor-pointer border-0 bg-transparent text-destructive" @click="errorMsg = ''"><X :size="13" /></button>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex flex-wrap items-center gap-2">
        <select v-model="stockTypeFilter" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="loadData">
          <option value="">全部库存属性</option>
          <option v-for="t in stockTypes" :key="t" :value="t">{{ STOCK_TYPE_LABEL[t] || t }}</option>
        </select>
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground" />
          <input v-model="refNo" type="text" placeholder="单号 / 关联单据..." class="h-[var(--row-h)] w-52 pl-8 pr-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none" @keyup.enter="loadData" />
        </div>
        <input v-model.number="warehouseId" type="number" placeholder="仓库 ID" class="h-[var(--row-h)] w-28 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none" />
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="loadData">搜索</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="reset">重置</button>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="flex items-center justify-center py-16 text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead>
            <tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">时间</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">仓库 / 库存属性</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">商品</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">类型</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">变动量</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">结存</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">来源</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">监管方式</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.ledgerId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[11px] font-mono-tnum text-muted-foreground">{{ row.createdAt.slice(0, 16).replace('T', ' ') }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">WH-{{ row.warehouseId }} / <span :class="row.customsStatus === 'bonded' || row.stockType === 'bonded' ? 'text-primary' : 'text-muted-foreground'" :title="`旧属性：${row.stockType}`">{{ dimensionText(row) }}</span></td>
              <td class="px-3 py-2.5 text-[12px] text-foreground"><button v-if="row.plmProductId" class="text-left text-primary hover:underline border-0 bg-transparent cursor-pointer p-0 text-[12px]" @click="openProduct(row.plmProductId)">{{ row.productName }}</button><span v-else>{{ row.productName }}</span></td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ CHANGE_TYPE_LABEL[row.changeType] || row.changeType }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum" :class="row.quantity >= 0 ? 'text-[var(--success)]' : 'text-destructive'">{{ row.quantity > 0 ? '+' : '' }}{{ row.quantity }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.balanceAfter }}</td>
              <td class="px-3 py-2.5 text-[11px] text-muted-foreground">{{ row.refType }} · {{ row.refNo }}</td>
              <td class="px-3 py-2.5 text-[11px] text-muted-foreground">{{ row.customsRegime || '—' }}</td>
            </tr>
            <tr v-if="rows.length === 0"><td colspan="8" class="text-center py-12 text-[13px] text-muted-foreground">暂无流水</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <ProductDetailDrawer :open="productOpen" :product-id="productId" @close="productOpen = false" />
  </div>
</template>
