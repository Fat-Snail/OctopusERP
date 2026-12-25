<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import PageHeader from '@/components/app/PageHeader.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'
import DataTable from './DataTable.vue'
import { getLabelingOrders, executeLabelingOrder } from '@/api/cross-border'
import type { LabelingOrder } from '@/api/cross-border/types'

const rows = ref<LabelingOrder[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-cross-border-labelingordersview', tabPath: '/serials/orders' })
const loading = ref(false)
const errorMsg = ref('')

// V2 P2：商品名 → PLM 详情（含 SKU 库存）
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
  try { rows.value = await getLabelingOrders() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(load)

async function execute(row: LabelingOrder) {
  try { await executeLabelingOrder(row.labelOrderId); await load() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '执行失败' }
}
</script>

<template>
  <div>
    <PageHeader title="贴标换标作业" sub="FNSKU 贴标 / 换标作业单与执行进度">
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
            <th v-for="c in [
    { key: 'labelOrderId', label: 'ID', mono: false }, { key: 'labelOrderNo', label: '作业单号', mono: true },
    { key: 'labelType', label: '类型', mono: false }, { key: 'productName', label: '商品', mono: false },
    { key: 'fromFnsku', label: '原FNSKU', mono: true }, { key: 'toFnsku', label: '目标FNSKU', mono: true },
    { key: 'quantity', label: '数量', align: 'right' as const, mono: false },
    { key: 'processedQty', label: '已处理', align: 'right' as const, mono: false }, { key: 'status', label: '状态', mono: false },
  ]" :key="c.key" class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">{{ c.label }}</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.labelOrderId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td v-for="c in [
    { key: 'labelOrderId', label: 'ID', mono: false }, { key: 'labelOrderNo', label: '作业单号', mono: true },
    { key: 'labelType', label: '类型', mono: false }, { key: 'productName', label: '商品', mono: false },
    { key: 'fromFnsku', label: '原FNSKU', mono: true }, { key: 'toFnsku', label: '目标FNSKU', mono: true },
    { key: 'quantity', label: '数量', align: 'right' as const, mono: false },
    { key: 'processedQty', label: '已处理', align: 'right' as const, mono: false }, { key: 'status', label: '状态', mono: false },
  ]" :key="c.key" class="px-3 py-2.5 text-[12px] text-foreground" :class="c.mono ? 'font-mono-tnum' : ''"><button v-if="c.key === 'productName'" class="text-left text-primary hover:underline border-0 bg-transparent cursor-pointer p-0 text-[12px]" @click="openProduct(row.plmProductId, row.productName)">{{ row.productName }}</button><span v-else>{{ row[c.key as keyof typeof row] ?? '—' }}</span></td>
              <td class="px-3 py-2.5 text-right text-[12px]">
                  <button v-if="row.status === 'draft' || row.status === 'processing'" class="text-primary cursor-pointer border-0 bg-transparent" @click="execute(row as LabelingOrder)">执行</button>
                  <span v-else class="text-muted-foreground">—</span>
                </td>
            </tr>
            <tr v-if="filteredRows.length === 0"><td :colspan="[
    { key: 'labelOrderId', label: 'ID', mono: false }, { key: 'labelOrderNo', label: '作业单号', mono: true },
    { key: 'labelType', label: '类型', mono: false }, { key: 'productName', label: '商品', mono: false },
    { key: 'fromFnsku', label: '原FNSKU', mono: true }, { key: 'toFnsku', label: '目标FNSKU', mono: true },
    { key: 'quantity', label: '数量', align: 'right' as const, mono: false },
    { key: 'processedQty', label: '已处理', align: 'right' as const, mono: false }, { key: 'status', label: '状态', mono: false },
  ].length + (1)" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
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
