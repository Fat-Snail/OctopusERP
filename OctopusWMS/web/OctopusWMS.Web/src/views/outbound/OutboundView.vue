<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useCustomFilter } from '@/composables/useCustomFilter'
import { WMS_PAGED_FIELDS } from '@/lib/wmsFilterFields'
import type { FilterGroup } from '@/lib/filterRules'
import { ref, onActivated, computed, h, onMounted, onUnmounted } from 'vue'
import { useRoute } from 'vue-router'
import {
  useTable,
  coreFeatures,
  columnVisibilityFeature,
  createColumnHelper,
  FlexRender,
} from '@tanstack/vue-table'
import type { ColumnVisibilityState } from '@tanstack/vue-table'

const features = { ...coreFeatures, columnVisibilityFeature }
import { Plus, X, Settings2, Search } from '@lucide/vue'
import { getOutboundList, getOutboundById } from '@/api/outbound'
import type { OutboundDetail, OutboundListRow, OutboundStatus } from '@/api/outbound/types'
import PageHeader from '@/components/app/PageHeader.vue'
import UserBadge from '@/components/app/UserBadge.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'

// V2 P2：出库单明细 → PLM 商品详情
const detailOpen = ref(false)
const detailLoading = ref(false)
const detail = ref<OutboundDetail | null>(null)
const drawerOpen = ref(false)
const drawerProductId = ref<number | null>(null)

async function openDetail(id: number) {
  detailOpen.value = true
  detailLoading.value = true
  detail.value = null
  try {
    detail.value = await getOutboundById(id)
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

const rows = ref<OutboundListRow[]>([])
const total = ref(0)
const loading = ref(false)
const pageNum = ref(1)
const pageSize = 20

const statusFilter = ref<OutboundStatus | ''>('')
const route = useRoute()
const keyword = ref(typeof route.query.keyword === 'string' ? route.query.keyword : '')

const filter = useCustomFilter({ pageKey: 'wms-outbound', tabPath: '/outbound', onChanged: () => { pageNum.value = 1; void loadData() } })

async function loadData() {
  loading.value = true
  try {
    const result = await getOutboundList({
      pageNum: pageNum.value,
      pageSize,
      status: statusFilter.value || undefined,
      keyword: keyword.value.trim() || undefined,
      rules: filter.rulesParam.value,
    })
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
  const res = await getOutboundList({ pageNum: 1, pageSize: 1, rules })
  return res.total
}
onActivated(loadData)

function search() { pageNum.value = 1; loadData() }
function reset() { statusFilter.value = ''; keyword.value = ''; pageNum.value = 1; loadData() }

onMounted(loadData)

const STORAGE_KEY = 'wms-outbound-list-cols-v1'
interface ColDef { key: string; label: string; defaultOn: boolean }
const ALL_COL_DEFS: ColDef[] = [
  { key: 'crmContractId', label: 'CRM 合同', defaultOn: false },
  { key: 'shippedAt',     label: '出库时间', defaultOn: true },
  { key: 'createdAt',     label: '创建时间', defaultOn: true },
]

function loadColVis(): ColumnVisibilityState {
  try { const r = localStorage.getItem(STORAGE_KEY); if (r) return JSON.parse(r) } catch { /* */ }
  return Object.fromEntries(ALL_COL_DEFS.map(c => [c.key, c.defaultOn]))
}
const colVisibility = ref<ColumnVisibilityState>(loadColVis())
const colPickerOpen = ref(false)

function toggleCol(key: string) {
  colVisibility.value = { ...colVisibility.value, [key]: !colVisibility.value[key] }
  localStorage.setItem(STORAGE_KEY, JSON.stringify(colVisibility.value))
}
function resetCols() {
  colVisibility.value = Object.fromEntries(ALL_COL_DEFS.map(c => [c.key, c.defaultOn]))
  localStorage.setItem(STORAGE_KEY, JSON.stringify(colVisibility.value))
}
function onDocClick(e: MouseEvent) {
  if (colPickerOpen.value && !(e.target as Element).closest('[data-col-picker]')) colPickerOpen.value = false
}
onMounted(() => document.addEventListener('click', onDocClick))
onUnmounted(() => document.removeEventListener('click', onDocClick))

function statusBadgeClass(status: OutboundStatus): string {
  if (status === 'shipped') return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
  if (status === 'picking') return 'bg-primary-soft text-[var(--primary-soft-fg)]'
  if (status === 'pending') return 'bg-[color-mix(in_oklch,var(--warning)_18%,transparent)] text-[var(--warning)]'
  return 'bg-muted text-muted-foreground'
}

const statusLabel: Record<OutboundStatus, string> = {
  pending: '待出库',
  picking: '拣货中',
  shipped: '已出库',
  cancelled: '已取消',
}

const columnHelper = createColumnHelper<typeof features, OutboundListRow>()
const columns = columnHelper.columns([
  columnHelper.accessor('outboundCode', {
    id: 'outboundCode',
    header: '出库单号',
    cell: info => h('span', { class: 'font-mono-tnum text-[11px]' }, info.getValue()),
    enableHiding: false,
  }),
  columnHelper.accessor('warehouseName', {
    id: 'warehouseName',
    header: '出货仓库',
    cell: info => h('span', { class: 'text-foreground' }, info.getValue()),
    enableHiding: false,
  }),
  columnHelper.accessor('status', {
    id: 'status',
    header: '状态',
    cell: info => h(
      'span',
      { class: `inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium ${statusBadgeClass(info.getValue())}` },
      statusLabel[info.getValue()]
    ),
    enableHiding: false,
  }),
  columnHelper.accessor('crmContractId', {
    id: 'crmContractId',
    header: 'CRM 合同',
    cell: info => h('span', { class: 'font-mono-tnum text-[11px] text-muted-foreground' }, info.getValue() ? `#${info.getValue()}` : '—'),
  }),
  columnHelper.accessor('shippedAt', {
    id: 'shippedAt',
    header: '出库时间',
    cell: info => h('span', { class: 'text-muted-foreground' }, info.getValue() ? info.getValue()!.slice(0, 10) : '—'),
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
    id: 'createdAt',
    header: '创建时间',
    cell: info => h('span', { class: 'font-mono-tnum text-[11px] text-muted-foreground' }, info.getValue().slice(0, 10)),
  }),
  columnHelper.accessor('outboundId', {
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
  state: { get columnVisibility() { return colVisibility.value } },
  onColumnVisibilityChange: u => {
    colVisibility.value = typeof u === 'function' ? u(colVisibility.value) : u
    localStorage.setItem(STORAGE_KEY, JSON.stringify(colVisibility.value))
  },
})

const totalPages = computed(() => Math.ceil(total.value / pageSize))
</script>

<template>
  <div>
    <PageHeader title="出库管理" :sub="`共 ${total} 条出库单`">
      <template #actions>
        <button
          class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
        >
          <Plus :size="13" />
          新建出库单
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="filter" :fields="WMS_PAGED_FIELDS.outbound" :count-matches="countMatches" />
      <!-- Filter bar -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] px-3 py-2.5 flex items-center gap-2 flex-wrap">
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground pointer-events-none" />
          <input
            v-model="keyword"
            placeholder="搜索出库单号/收货方/备注..."
            class="h-[var(--row-h)] pl-7 pr-3 w-[220px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            @keyup.enter="search"
          />
        </div>
        <button
          class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent"
          @click="search"
        >搜索</button>
        <select
          v-model="statusFilter"
          class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none"
          @change="search"
        >
          <option value="">全部状态</option>
          <option value="pending">待出库</option>
          <option value="picking">拣货中</option>
          <option value="shipped">已出库</option>
          <option value="cancelled">已取消</option>
        </select>
        <button
          class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-muted-foreground hover:text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent flex items-center gap-1"
          @click="reset"
        >
          <X :size="11" />重置
        </button>

        <!-- Column picker -->
        <div class="relative ml-auto" data-col-picker>
          <button
            class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-muted-foreground hover:text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent flex items-center gap-1.5"
            :class="colPickerOpen ? 'border-primary text-primary' : ''"
            @click.stop="colPickerOpen = !colPickerOpen"
          >
            <Settings2 :size="13" />列设置
          </button>
          <div
            v-if="colPickerOpen"
            class="absolute right-0 top-full mt-1 z-30 w-[160px] bg-card border border-border rounded-[var(--radius-lg)] shadow-lg p-2"
            @click.stop
          >
            <div class="text-[11px] text-muted-foreground px-2 py-1 mb-1">显示列</div>
            <label
              v-for="col in ALL_COL_DEFS"
              :key="col.key"
              class="flex items-center gap-2 px-2 py-1.5 rounded-[var(--radius)] hover:bg-subtle cursor-pointer text-[12px]"
            >
              <input type="checkbox" :checked="!!colVisibility[col.key]" class="w-3.5 h-3.5 accent-primary" @change="toggleCol(col.key)" />
              {{ col.label }}
            </label>
            <div class="border-t border-border mt-1 pt-1">
              <button class="w-full text-left px-2 py-1 text-[11px] text-muted-foreground hover:text-foreground cursor-pointer border-0 bg-transparent" @click="resetCols">恢复默认</button>
            </div>
          </div>
        </div>
      </div>

      <!-- Table -->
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
              <td v-for="cell in row.getVisibleCells()" :key="cell.id" class="px-3 py-2.5 text-[12px] text-foreground">
                <FlexRender :render="cell.column.columnDef.cell" :props="cell.getContext()" />
              </td>
            </tr>
            <tr v-if="rows.length === 0">
              <td :colspan="table.getVisibleFlatColumns().length" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- Pagination -->
      <div class="flex items-center justify-end text-[12px] text-muted-foreground gap-1">
        <button
          class="h-7 px-3 rounded-[var(--radius)] border border-input text-[12px] hover:bg-subtle transition-colors cursor-pointer bg-transparent disabled:opacity-40 disabled:cursor-not-allowed"
          :disabled="pageNum <= 1"
          @click="pageNum > 1 && (pageNum--, loadData())"
        >上一页</button>
        <span class="px-2 tabular-nums">{{ pageNum }} / {{ totalPages || 1 }}</span>
        <button
          class="h-7 px-3 rounded-[var(--radius)] border border-input text-[12px] hover:bg-subtle transition-colors cursor-pointer bg-transparent disabled:opacity-40 disabled:cursor-not-allowed"
          :disabled="pageNum >= totalPages"
          @click="pageNum < totalPages && (pageNum++, loadData())"
        >下一页</button>
      </div>
    </div>

    <div v-if="detailOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="detailOpen = false">
      <div class="w-full max-w-2xl bg-card border border-border rounded-[var(--radius-lg)] shadow-xl">
        <div class="flex items-center justify-between px-5 py-3.5 border-b border-border">
          <h2 class="text-[15px] font-semibold text-foreground">出库明细 · {{ detail?.outboundCode || '加载中…' }}</h2>
          <button class="border-0 bg-transparent cursor-pointer text-muted-foreground" @click="detailOpen = false"><X :size="16" /></button>
        </div>
        <div class="p-5 space-y-3">
          <div v-if="detailLoading" class="py-6 text-center text-[12px] text-muted-foreground">加载中…</div>
          <table v-else class="w-full border-collapse text-[12px]">
            <thead>
              <tr class="bg-[var(--subtle)] text-[11px] text-muted-foreground">
                <th class="text-left px-3 py-2 font-medium border-b border-border">商品</th>
                <th class="text-left px-3 py-2 font-medium border-b border-border">规格</th>
                <th class="text-right px-3 py-2 font-medium border-b border-border">需求</th>
                <th class="text-right px-3 py-2 font-medium border-b border-border">已发</th>
                <th class="text-left px-3 py-2 font-medium border-b border-border">单位</th>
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
                <td class="px-3 py-2 text-right font-mono-tnum">{{ item.requestedQty ?? item.quantity ?? '—' }}</td>
                <td class="px-3 py-2 text-right font-mono-tnum">{{ item.shippedQty ?? '—' }}</td>
                <td class="px-3 py-2 text-muted-foreground">{{ item.unit || '—' }}</td>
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
