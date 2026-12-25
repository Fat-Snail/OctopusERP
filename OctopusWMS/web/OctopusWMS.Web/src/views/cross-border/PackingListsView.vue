<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import PageHeader from '@/components/app/PageHeader.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'
import { getPackingLists } from '@/api/cross-border'
import type { PackingList } from '@/api/cross-border/types'

const columns = [
  { key: 'packingListId', label: 'ID', mono: false },
  { key: 'packingListNo', label: '装箱单号', mono: true },
  { key: 'containerNo', label: '柜号', mono: true },
  { key: 'warehouseId', label: '仓库ID', mono: false },
  { key: 'packageCount', label: '箱数', mono: false },
  { key: 'grossWeight', label: '毛重', mono: true },
  { key: 'volume', label: '体积', mono: true },
  { key: 'createdAt', label: '创建时间', mono: false },
] as const

const rows = ref<PackingList[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-cross-border-packinglistsview', tabPath: '/packing/lists' })
const selected = ref<PackingList | null>(null)
const loading = ref(false)
const errorMsg = ref('')

// V2 P2：装箱明细商品名 → PLM 详情（含 SKU 库存）
const productOpen = ref(false)
const productId = ref<number | null>(null)
const productTitle = ref('')
function openProduct(id: number, name: string) {
  if (!id) return
  productId.value = id
  productTitle.value = name
  productOpen.value = true
}

async function load() {
  loading.value = true; errorMsg.value = ''
  try { rows.value = await getPackingLists() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(load)
</script>

<template>
  <div>
    <PageHeader title="装箱单" sub="箱唛 / 箱号 / 柜号 / 每箱 SKU 与数量，支持按箱收货">
      <template #actions>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="load">刷新</button>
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
            <th v-for="c in columns" :key="c.key" class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">{{ c.label }}</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.packingListId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td v-for="c in columns" :key="c.key" class="px-3 py-2.5 text-[12px] text-foreground" :class="c.mono ? 'font-mono-tnum' : ''">{{ row[c.key] ?? '—' }}</td>
              <td class="px-3 py-2.5 text-right text-[12px]"><button class="text-primary cursor-pointer border-0 bg-transparent" @click="selected = row">明细</button></td>
            </tr>
            <tr v-if="filteredRows.length === 0"><td :colspan="columns.length + 1" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <div v-if="selected" class="fixed inset-0 bg-black/40 flex items-center justify-center z-50" @click.self="selected = null">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-[680px] p-5">
        <h2 class="text-[15px] font-medium text-foreground mb-3">箱内明细 · {{ selected.packingListNo }}</h2>
        <table class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">箱号</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">SKU</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">商品</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">应收</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">实收</th>
          </tr></thead>
          <tbody>
            <tr v-for="(item, i) in selected.items" :key="i" class="border-b border-border last:border-0">
              <td class="px-3 py-2 text-[12px] text-foreground">{{ item.boxNo }}</td>
              <td class="px-3 py-2 text-[12px] text-foreground">{{ item.productCode }}</td>
              <td class="px-3 py-2 text-[12px] text-foreground"><button class="text-left text-primary hover:underline border-0 bg-transparent cursor-pointer p-0 text-[12px]" @click="openProduct(item.plmProductId, item.productName)">{{ item.productName }}</button></td>
              <td class="px-3 py-2 text-[12px] text-right font-mono-tnum text-foreground">{{ item.quantity }}</td>
              <td class="px-3 py-2 text-[12px] text-right font-mono-tnum text-foreground">{{ item.receivedQty }}</td>
            </tr>
          </tbody>
        </table>
        <div class="flex justify-end pt-3"><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="selected = null">关闭</button></div>
      </div>
    </div>

    <ProductDetailDrawer
      :open="productOpen"
      :product-id="productId"
      :title="productTitle"
      @close="productOpen = false"
    />
  </div>
</template>
