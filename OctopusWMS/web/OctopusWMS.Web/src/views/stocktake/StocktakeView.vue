<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useCustomFilter } from '@/composables/useCustomFilter'
import { WMS_PAGED_FIELDS } from '@/lib/wmsFilterFields'
import type { FilterGroup } from '@/lib/filterRules'
import { ref, onActivated, h, onMounted } from 'vue'
import {
  useTable,
  coreFeatures,
  columnVisibilityFeature,
  createColumnHelper,
  FlexRender,
} from '@tanstack/vue-table'

const features = { ...coreFeatures, columnVisibilityFeature }
import { Plus, X } from '@lucide/vue'
import { getStocktakeList, getStocktakeById, createStocktake, applyStocktakeDiff } from '@/api/stocktake'
import type { StocktakeDetail, StocktakeListRow, StocktakeStatus } from '@/api/stocktake/types'
import PageHeader from '@/components/app/PageHeader.vue'
import UserBadge from '@/components/app/UserBadge.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'

// V2 P2：盘点明细 → PLM 商品详情
const detailOpen = ref(false)
const detailLoading = ref(false)
const detail = ref<StocktakeDetail | null>(null)
const drawerOpen = ref(false)
const drawerProductId = ref<number | null>(null)

async function openDetail(id: number) {
  detailOpen.value = true
  detailLoading.value = true
  detail.value = null
  try {
    detail.value = await getStocktakeById(id)
  } catch {
    detail.value = null
  } finally {
    detailLoading.value = false
  }
}

function openProduct(id: number | null | undefined) {
  if (!id) return
  drawerProductId.value = id
  drawerOpen.value = true
}

const rows = ref<StocktakeListRow[]>([])
const total = ref(0)
const loading = ref(false)
const stockTypeFilter = ref('')
const createOpen = ref(false)
const createWarehouseId = ref(1)
const createStockType = ref('duty_paid')
const STOCK_TYPE_LABEL: Record<string, string> = {
  duty_paid: '完税', bonded: '保税', inspect: '待检', defect: '不良', return: '退运',
}

const filter = useCustomFilter({ pageKey: 'wms-stocktake', tabPath: '/stocktake', onChanged: () => { void loadData() } })

async function loadData() {
  loading.value = true
  try {
    const result = await getStocktakeList({ pageNum: 1, pageSize: 50, stockType: stockTypeFilter.value || undefined, rules: filter.rulesParam.value })
    rows.value = result.rows
    total.value = result.total
  } catch {
    rows.value = []
  } finally {
    loading.value = false
  }
}

async function countMatches(group: FilterGroup): Promise<number> {
  const rules = group.rules.length ? JSON.stringify(group) : undefined
  const res = await getStocktakeList({ pageNum: 1, pageSize: 1, rules })
  return res.total
}
onActivated(loadData)

onMounted(loadData)

async function handleCreate() {
  await createStocktake(createWarehouseId.value, '', createStockType.value)
  createOpen.value = false
  await loadData()
}

async function handleApply(row: StocktakeListRow) {
  await applyStocktakeDiff(row.stocktakeId)
  await loadData()
}

function statusBadgeClass(status: StocktakeStatus): string {
  if (status === 'completed') return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
  if (status === 'in_progress') return 'bg-primary-soft text-[var(--primary-soft-fg)]'
  if (status === 'pending') return 'bg-[color-mix(in_oklch,var(--warning)_18%,transparent)] text-[var(--warning)]'
  return 'bg-muted text-muted-foreground'
}

const statusLabel: Record<StocktakeStatus, string> = {
  pending: '待盘点',
  in_progress: '盘点中',
  completed: '已完成',
  applied: '已过账',
  cancelled: '已取消',
}

const columnHelper = createColumnHelper<typeof features, StocktakeListRow>()
const columns = columnHelper.columns([
  columnHelper.accessor('stocktakeCode', {
    header: '盘点单号',
    cell: info => h('span', { class: 'font-mono-tnum text-[11px]' }, info.getValue()),
  }),
  columnHelper.accessor('warehouseName', {
    header: '盘点仓库',
    cell: info => h('span', { class: 'text-foreground' }, info.getValue()),
  }),
  columnHelper.accessor('status', {
    header: '状态',
    cell: info => h('span', { class: 'inline-flex items-center gap-2' }, [
      h('span', {
        class: `inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium ${statusBadgeClass(info.getValue())}`,
      }, statusLabel[info.getValue()]),
      info.getValue() === 'completed'
        ? h('button', {
            class: 'border-0 bg-transparent cursor-pointer text-primary text-[11px] hover:underline',
            onClick: () => handleApply(info.row.original),
          }, '差异过账')
        : null,
    ].filter(Boolean)),
  }),
  columnHelper.accessor('completedAt', {
    header: '完成时间',
    cell: info => h('span', { class: 'text-muted-foreground' }, info.getValue() ? info.getValue()!.slice(0, 10) : '—'),
  }),
  columnHelper.accessor('remark', {
    header: '备注',
    cell: info => h('span', { class: 'text-muted-foreground' }, info.getValue() ?? '—'),
  }),
  columnHelper.accessor('createdByDisplay', {
    id: 'createdByDisplay',
    header: '创建人',
    cell: info => h(UserBadge, {
      display: info.getValue(),
      name: info.row.original.createdByName,
      dept: info.row.original.createdByDept,
    }),
  }),
  columnHelper.accessor('createdAt', {
    header: '创建时间',
    cell: info => h('span', { class: 'font-mono-tnum text-[11px] text-muted-foreground' }, info.getValue().slice(0, 10)),
  }),
  columnHelper.accessor('stocktakeId', {
    id: 'detail',
    header: '明细',
    cell: info => h('button', {
      class: 'border-0 bg-transparent p-0 cursor-pointer text-[11px] text-primary hover:underline',
      onClick: () => openDetail(info.getValue()),
    }, '查看商品'),
    enableHiding: false,
  }),
])

const table = useTable({
  features,
  get data() { return rows.value },
  columns,
})
</script>

<template>
  <div>
    <PageHeader title="盘点管理" :sub="`共 ${total} 条盘点单`">
      <template #actions>
        <select v-model="stockTypeFilter" class="h-8 rounded-[var(--radius)] border border-input bg-card px-2 text-[12px] text-foreground focus-visible:outline-none" @change="loadData">
          <option value="">全部属性</option>
          <option v-for="(label, key) in STOCK_TYPE_LABEL" :key="key" :value="key">{{ label }}</option>
        </select>
        <button
          class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
          @click="createOpen = true"
        >
          <Plus :size="13" />
          发起盘点
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="filter" :fields="WMS_PAGED_FIELDS.stocktake" :count-matches="countMatches" />
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="flex items-center justify-center py-16 text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead>
            <tr v-for="hg in table.getHeaderGroups()" :key="hg.id">
              <th
                v-for="header in hg.headers"
                :key="header.id"
                class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground bg-[var(--subtle)] px-3 py-2.5 font-medium border-b border-border"
              >
                <FlexRender :render="header.column.columnDef.header" :props="header.getContext()" />
              </th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="row in table.getRowModel().rows"
              :key="row.id"
              class="border-b border-border last:border-0 hover:bg-[var(--subtle)] transition-colors"
            >
              <td
                v-for="cell in row.getVisibleCells()"
                :key="cell.id"
                class="px-3 py-2.5 text-[12px] text-foreground"
              >
                <FlexRender :render="cell.column.columnDef.cell" :props="cell.getContext()" />
              </td>
            </tr>
            <tr v-if="rows.length === 0">
              <td :colspan="columns.length" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <div v-if="createOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="createOpen = false">
      <div class="w-full max-w-sm bg-card border border-border rounded-[var(--radius-lg)] shadow-xl p-5">
        <h2 class="text-[15px] font-semibold text-foreground mb-4">发起盘点</h2>
        <div class="space-y-3">
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">仓库 ID</label>
            <input v-model.number="createWarehouseId" type="number" min="1" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">库存属性</label>
            <select v-model="createStockType" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground">
              <option v-for="(label, key) in STOCK_TYPE_LABEL" :key="key" :value="key">{{ label }}</option>
            </select>
          </div>
        </div>
        <div class="flex justify-end gap-2 mt-5">
          <button class="h-8 px-4 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="createOpen = false">取消</button>
          <button class="h-8 px-4 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="handleCreate">创建</button>
        </div>
      </div>
    </div>
    <div v-if="detailOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="detailOpen = false">
      <div class="w-full max-w-2xl bg-card border border-border rounded-[var(--radius-lg)] shadow-xl">
        <div class="flex items-center justify-between px-5 py-3.5 border-b border-border">
          <h2 class="text-[15px] font-semibold text-foreground">盘点明细 · {{ detail?.stocktakeCode || '加载中…' }}</h2>
          <button class="border-0 bg-transparent cursor-pointer text-muted-foreground" @click="detailOpen = false"><X :size="16" /></button>
        </div>
        <div class="p-5">
          <div v-if="detailLoading" class="py-6 text-center text-[12px] text-muted-foreground">加载中…</div>
          <table v-else class="w-full border-collapse text-[12px]">
            <thead>
              <tr class="bg-[var(--subtle)] text-[11px] text-muted-foreground">
                <th class="text-left px-3 py-2 font-medium border-b border-border">商品</th>
                <th class="text-left px-3 py-2 font-medium border-b border-border">规格</th>
                <th class="text-right px-3 py-2 font-medium border-b border-border">账面</th>
                <th class="text-right px-3 py-2 font-medium border-b border-border">实盘</th>
                <th class="text-right px-3 py-2 font-medium border-b border-border">差异</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="item in detail?.items ?? []" :key="item.itemId" class="border-b border-border last:border-0">
                <td class="px-3 py-2">
                  <button
                    class="border-0 bg-transparent p-0 cursor-pointer text-left text-foreground hover:text-primary hover:underline disabled:cursor-default disabled:hover:text-foreground disabled:hover:no-underline"
                    :disabled="!item.plmProductId"
                    :title="item.plmProductId ? '查看 PLM 商品详情' : '该明细未关联 PLM 商品'"
                    @click="openProduct(item.plmProductId)"
                  >{{ item.productName }}</button>
                </td>
                <td class="px-3 py-2 text-muted-foreground">{{ item.spec || '—' }}</td>
                <td class="px-3 py-2 text-right font-mono-tnum">{{ item.bookQty ?? item.systemQuantity ?? '—' }}</td>
                <td class="px-3 py-2 text-right font-mono-tnum">{{ item.actualQty ?? item.actualQuantity ?? '—' }}</td>
                <td class="px-3 py-2 text-right font-mono-tnum">{{ item.diffQty ?? item.difference ?? '—' }}</td>
              </tr>
              <tr v-if="!detail?.items?.length">
                <td colspan="5" class="px-3 py-8 text-center text-muted-foreground">暂无明细</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </div>

    <ProductDetailDrawer :open="drawerOpen" :product-id="drawerProductId" @close="drawerOpen = false" />
  </div>
</template>
