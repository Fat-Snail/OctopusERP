<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, computed, onMounted } from 'vue'
import { Search } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getCrossBorderStock } from '@/api/cross-border-stock'
import type { CrossBorderStockRow } from '@/api/cross-border-stock/types'
import { STOCK_TYPE_LABEL, STOCK_STATUS_LABEL, CUSTOMS_STATUS_LABEL, WAREHOUSE_TYPE_LABEL } from '@/api/cross-border-stock/types'

const rows = ref<CrossBorderStockRow[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-cross-border-stock-crossborderinventoryview', tabPath: '/cross-border-stock' })
const loading = ref(false)
const errorMsg = ref('')
const country = ref('')
const warehouseType = ref('')
const stockType = ref('')
const stockStatus = ref('')
const customsStatus = ref('')
const keyword = ref('')

/** 阶段 3.2：双维度展示文案；缺字段的旧数据回退到单值库存属性。 */
function dimensionText(row: CrossBorderStockRow): string {
  const quality = row.stockStatus ? STOCK_STATUS_LABEL[row.stockStatus] ?? row.stockStatus : null
  const customs = row.customsStatus && row.customsStatus !== 'none'
    ? CUSTOMS_STATUS_LABEL[row.customsStatus] ?? row.customsStatus : null
  if (quality && customs) return `${quality} · ${customs}`
  return STOCK_TYPE_LABEL[row.stockType] || row.stockType
}

const totals = computed(() => ({
  available: rows.value.reduce((s, r) => s + r.availableQty, 0),
  locked: rows.value.reduce((s, r) => s + r.lockedQty, 0),
  inTransit: rows.value.reduce((s, r) => s + r.inTransitQty, 0),
}))

async function loadData() {
  loading.value = true
  errorMsg.value = ''
  try {
    const result = await getCrossBorderStock({
      countryCode: country.value || undefined,
      warehouseType: warehouseType.value || undefined,
      stockType: stockType.value || undefined,
      stockStatus: stockStatus.value || undefined,
      customsStatus: customsStatus.value || undefined,
      keyword: keyword.value || undefined,
    })
    rows.value = result.rows
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
    rows.value = []
  } finally {
    loading.value = false
  }
}

onMounted(loadData)

function reset() { country.value = ''; warehouseType.value = ''; stockType.value = ''; stockStatus.value = ''; customsStatus.value = ''; keyword.value = ''; loadData() }
</script>

<template>
  <div>
    <PageHeader title="跨境库存总览" sub="按国家 / 仓 / 货主 / 库存属性汇总，在途不进可售">
      <template #actions>
        <div class="flex gap-4 text-[12px]">
          <span class="text-muted-foreground">可售 <b class="text-foreground ml-1">{{ totals.available }}</b></span>
          <span class="text-muted-foreground">占用 <b class="text-foreground ml-1">{{ totals.locked }}</b></span>
          <span class="text-muted-foreground">在途 <b class="text-primary ml-1">{{ totals.inTransit }}</b></span>
        </div>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>

    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex flex-wrap items-center gap-2">
        <input v-model="country" type="text" placeholder="国家 US/CN" maxlength="2" class="h-[var(--row-h)] w-32 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none" @keyup.enter="loadData" />
        <select v-model="warehouseType" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="loadData">
          <option value="">全部仓型</option>
          <option v-for="(label, key) in WAREHOUSE_TYPE_LABEL" :key="key" :value="key">{{ label }}</option>
        </select>
        <select v-model="stockType" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" title="旧库存属性（兼容筛选）" @change="loadData">
          <option value="">全部库存属性</option>
          <option v-for="(label, key) in STOCK_TYPE_LABEL" :key="key" :value="key">{{ label }}</option>
        </select>
        <select v-model="stockStatus" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" title="按质量状态筛选" @change="loadData">
          <option value="">全部质量状态</option>
          <option v-for="(label, key) in STOCK_STATUS_LABEL" :key="key" :value="key">{{ label }}</option>
        </select>
        <select v-model="customsStatus" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" title="按监管状态筛选" @change="loadData">
          <option value="">全部监管状态</option>
          <option v-for="(label, key) in CUSTOMS_STATUS_LABEL" :key="key" :value="key">{{ label }}</option>
        </select>
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground" />
          <input v-model="keyword" type="text" placeholder="仓库 / 商品 / SKU" class="h-[var(--row-h)] w-52 pl-8 pr-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none" @keyup.enter="loadData" />
        </div>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="loadData">搜索</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="reset">重置</button>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="flex items-center justify-center py-16 text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead>
            <tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">国家</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">仓库</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">仓型</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">货主</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">库存属性</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">可售</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">占用</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">在途</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">合计</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="(row, idx) in filteredRows" :key="idx" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.countryCode }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ row.warehouseName }} <span class="text-muted-foreground">#{{ row.warehouseId }}</span></td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ WAREHOUSE_TYPE_LABEL[row.warehouseType] || row.warehouseType }}</td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ row.ownerId || '自营' }}</td>
              <td class="px-3 py-2.5 text-[12px]" :class="row.customsStatus === 'bonded' || row.stockType === 'bonded' ? 'text-primary' : 'text-foreground'" :title="`旧属性：${row.stockType}`">{{ dimensionText(row) }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ row.availableQty }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-muted-foreground">{{ row.lockedQty }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-primary">{{ row.inTransitQty }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ row.totalQty }}</td>
            </tr>
            <tr v-if="filteredRows.length === 0"><td colspan="9" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
