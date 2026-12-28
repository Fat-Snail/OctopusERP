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
import { AlertTriangle, Search, X, Settings2, PackageCheck, ArrowUpDown, ArrowDown, ArrowUp } from '@lucide/vue'
import { getInventoryList, checkKitting } from '@/api/inventory'
import type { InventoryRow, KittingResult } from '@/api/inventory/types'
import { getOmsOrderLockDetail, type OmsOrderLockDetail } from '@/api/oms-order-locks'
import { STOCK_STATUS_LABEL, CUSTOMS_STATUS_LABEL } from '@/api/inventory/types'
import PageHeader from '@/components/app/PageHeader.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'

const drawerOpen = ref(false)
const drawerProductId = ref<number | null>(null)
function openProduct(id: number | null) {
  if (!id) return
  drawerProductId.value = id
  drawerOpen.value = true
}

// ── OMS 订单锁库下钻：查看锁定订单、订单归属公司与销售人员 ──────────
const lockDetailOpen = ref(false)
const lockDetail = ref<OmsOrderLockDetail | null>(null)
const lockDetailLoading = ref(false)
const lockDetailError = ref('')
const lockDetailTitle = ref('')
async function openOrderLocks(row: InventoryRow) {
  if (!row.sku || !row.warehouseCode) return
  lockDetailTitle.value = `${row.productName} · ${row.sku} / ${row.warehouseName}`
  lockDetailOpen.value = true
  lockDetail.value = null
  lockDetailError.value = ''
  lockDetailLoading.value = true
  try {
    lockDetail.value = await getOmsOrderLockDetail(row.sku, row.warehouseCode)
  } catch (e: unknown) {
    const msg = (e as { message?: string })?.message || ''
    lockDetailError.value = msg || '锁库明细加载失败，请稍后重试'
  } finally {
    lockDetailLoading.value = false
  }
}
function fmtDateTime(v: string | null) {
  if (!v) return '—'
  const d = new Date(v)
  if (Number.isNaN(d.getTime())) return v.slice(0, 19)
  const p = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`
}

const rows = ref<InventoryRow[]>([])
const total = ref(0)
const loading = ref(false)
const loadError = ref('')
const pageNum = ref(1)
const pageSize = 20

const route = useRoute()
const keyword = ref(typeof route.query.keyword === 'string' ? route.query.keyword : '')
const stockTypeFilter = ref('')
const stockStatusFilter = ref('')
const customsStatusFilter = ref('')
const STOCK_TYPES: Record<string, string> = {
  duty_paid: '完税', bonded: '保税', inspect: '待检', defect: '不良', return: '退运',
}

/**
 * 阶段 3.2：双维度展示文案；缺字段的旧数据回退到单值 stockType 标签。
 * 普通仓（质量可用 + 监管 none）旧单值会兜底成 unknown，不可直接展示，按双维度显示为「可用」。
 */
function dimensionText(row: InventoryRow): string {
  const quality = row.stockStatus ? STOCK_STATUS_LABEL[row.stockStatus] ?? row.stockStatus : null
  const customs = row.customsStatus && row.customsStatus !== 'none'
    ? CUSTOMS_STATUS_LABEL[row.customsStatus] ?? row.customsStatus : null
  if (quality && customs) return `${quality} · ${customs}`
  if (quality) return quality
  return STOCK_TYPES[row.stockType] ?? row.stockType
}

// ── 齐套检查：成品 SKU + 数量 → 齐套率 / 物料缺口 ─────────────────
const kittingOpen = ref(false)
const kittingSku = ref('MC-FRXX-LM-054-A')
const kittingQty = ref(500)
const kittingLoading = ref(false)
const kittingError = ref('')
const kittingResult = ref<KittingResult | null>(null)
const finishedSkus = [
  { sku: 'MC-FRXX-LM-054-A', name: '鸣潮·凡人联名盲盒' },
  { sku: 'TQ-ETWJ-QC-044-1', name: '童趣系列·霹雳赛车' },
  { sku: 'TQ-ETWJ-WO-014-1', name: '童趣系列·艾莎公主玩偶' },
]

function openKitting() {
  kittingOpen.value = true
  kittingResult.value = null
  kittingError.value = ''
  runKitting()
}

async function runKitting() {
  if (!kittingSku.value.trim() || kittingQty.value <= 0) {
    kittingError.value = '请选择成品 SKU 并填写大于 0 的数量'
    kittingResult.value = null
    return
  }
  kittingLoading.value = true
  kittingError.value = ''
  try {
    kittingResult.value = await checkKitting(kittingSku.value.trim(), kittingQty.value)
  } catch (e: unknown) {
    const msg = (e as { response?: { data?: { msg?: string } }; message?: string })
    kittingResult.value = null
    kittingError.value = msg.response?.data?.msg || msg.message || '齐套检查失败'
  } finally {
    kittingLoading.value = false
  }
}

const filter = useCustomFilter({ pageKey: 'wms-inventory', tabPath: '/inventory', onChanged: () => { pageNum.value = 1; void loadData() } })

// 锁库数量排序：无 → 降序 → 升序 → 无，排序在后端按全部匹配库存完成
const lockSort = ref<'none' | 'desc' | 'asc'>('none')
function toggleLockSort() {
  lockSort.value = lockSort.value === 'none' ? 'desc' : lockSort.value === 'desc' ? 'asc' : 'none'
  pageNum.value = 1
  void loadData()
}

async function loadData() {
  loading.value = true
  loadError.value = ''
  try {
    const result = await getInventoryList({
      pageNum: pageNum.value,
      pageSize,
      keyword: keyword.value || undefined,
      stockType: stockTypeFilter.value || undefined,
      stockStatus: stockStatusFilter.value || undefined,
      customsStatus: customsStatusFilter.value || undefined,
      rules: filter.rulesParam.value,
      orderBy: lockSort.value === 'none' ? undefined : 'orderLockQty',
      orderDir: lockSort.value === 'none' ? undefined : lockSort.value,
    })
    rows.value = result.rows
    total.value = result.total
  } catch (e: unknown) {
    rows.value = []
    total.value = 0
    const msg = (e as { response?: { status?: number }; message?: string; code?: string })
    loadError.value = msg.code === 'ECONNABORTED'
      ? '库存数据加载超时，请确认 WMS 后端服务是否已启动'
      : msg.response?.status === 401
        ? '登录已失效，请重新登录'
        : `库存数据加载失败：${msg.message || '请检查 WMS 后端服务'}`
  } finally {
    loading.value = false
  }
}

async function countMatches(group: FilterGroup): Promise<number> {
  const rules = group.rules.length ? JSON.stringify(group) : undefined
  const res = await getInventoryList({ pageNum: 1, pageSize: 1, rules })
  return res.total
}
onActivated(loadData)

function search() { pageNum.value = 1; loadData() }
function reset() { keyword.value = ''; stockTypeFilter.value = ''; stockStatusFilter.value = ''; customsStatusFilter.value = ''; pageNum.value = 1; loadData() }

onMounted(loadData)

const STORAGE_KEY = 'wms-inventory-list-cols-v1'
interface ColDef { key: string; label: string; defaultOn: boolean }
const ALL_COL_DEFS: ColDef[] = [
  { key: 'stockType',        label: '库存属性', defaultOn: true },
  { key: 'sku',              label: 'SKU',    defaultOn: true },
  { key: 'quantity',         label: '库存量', defaultOn: true },
  { key: 'reservedQuantity', label: '已占用', defaultOn: false },
  { key: 'orderLockQty',     label: '锁库数量', defaultOn: true },
  { key: 'availableQuantity',label: '可用量', defaultOn: true },
  { key: 'unit',             label: '单位',   defaultOn: false },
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

function stockBadgeClass(row: InventoryRow): string {
  if (row.availableQuantity <= row.safetyStock) {
    return 'bg-[color-mix(in_oklch,var(--danger)_14%,transparent)] text-[var(--danger)]'
  }
  return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
}

const columnHelper = createColumnHelper<typeof features, InventoryRow>()
const columns = columnHelper.columns([
  columnHelper.accessor('warehouseName', {
    id: 'warehouseName',
    header: '仓库',
    cell: info => h('span', { class: 'text-muted-foreground text-[11px]' }, info.getValue()),
    enableHiding: false,
  }),
  columnHelper.accessor('productName', {
    id: 'productName',
    header: '商品',
    cell: ({ row }) => h(
      'button',
      {
        class: 'font-medium text-foreground hover:text-primary hover:underline border-0 bg-transparent p-0 cursor-pointer text-left',
        title: '查看 PLM 商品详情',
        onClick: () => openProduct(row.original.plmProductId),
      },
      row.getValue('productName')
    ),
    enableHiding: false,
  }),
  columnHelper.accessor('stockType', {
    id: 'stockType',
    header: '库存属性',
    cell: ({ row }) => h('span', {
      class: `inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium ${row.original.customsStatus === 'bonded' || row.original.stockType === 'bonded' ? 'bg-primary-soft text-primary-soft-fg' : 'bg-muted text-muted-foreground'}`,
      title: `质量：${row.original.stockStatus || '-'} / 监管：${row.original.customsStatus || '-'} / 旧属性：${row.original.stockType}`,
    }, dimensionText(row.original)),
  }),
  columnHelper.accessor('sku', {
    id: 'sku',
    header: 'SKU',
    cell: info => h('span', { class: 'font-mono-tnum text-[11px] text-muted-foreground' }, info.getValue() ?? '—'),
  }),
  columnHelper.accessor('quantity', {
    id: 'quantity',
    header: '库存量',
    cell: info => h('span', { class: 'font-mono-tnum text-right' }, info.getValue()),
  }),
  columnHelper.accessor('reservedQuantity', {
    id: 'reservedQuantity',
    header: '已占用',
    cell: info => h('span', { class: 'font-mono-tnum text-[11px] text-muted-foreground' }, info.getValue()),
  }),
  columnHelper.accessor('orderLockQty', {
    id: 'orderLockQty',
    header: '锁库数量',
    cell: ({ row }) => {
      const qty = row.original.orderLockQty ?? 0
      return h(
        'button',
        {
          class: qty > 0
            ? 'font-mono-tnum text-[11px] font-medium text-primary hover:underline cursor-pointer border-0 bg-transparent p-0'
            : 'font-mono-tnum text-[11px] text-muted-foreground cursor-pointer border-0 bg-transparent p-0 hover:text-foreground',
          title: '查看锁库订单、订单归属公司与销售人员',
          onClick: () => openOrderLocks(row.original),
        },
        String(qty),
      )
    },
  }),
  columnHelper.accessor('availableQuantity', {
    id: 'availableQuantity',
    header: '可用量',
    cell: ({ row }) => h(
      'span',
      { class: `inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-medium ${stockBadgeClass(row.original)}` },
      [
        row.original.availableQuantity <= row.original.safetyStock ? h(AlertTriangle, { size: 10 }) : null,
        String(row.original.availableQuantity),
      ].filter(Boolean)
    ),
  }),
  columnHelper.accessor('unit', {
    id: 'unit',
    header: '单位',
    cell: info => h('span', { class: 'text-muted-foreground' }, info.getValue() ?? '—'),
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
    <PageHeader title="库存查询" :sub="`共 ${total} 条库存记录`" />

    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="filter" :fields="WMS_PAGED_FIELDS.inventory" :count-matches="countMatches" />
      <!-- Search bar -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] px-3 py-2.5 flex items-center gap-2 flex-wrap">
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground pointer-events-none" />
          <input
            v-model="keyword"
            placeholder="搜索仓库或商品名称..."
            class="h-[var(--row-h)] pl-7 pr-3 w-[220px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            @keyup.enter="search"
          />
        </div>
        <select
          v-model="stockTypeFilter"
          class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-2 text-[12px] text-foreground focus-visible:outline-none"
          @change="search"
        >
          <option value="">全部库存属性</option>
          <option v-for="(label, key) in STOCK_TYPES" :key="key" :value="key">{{ label }}</option>
        </select>
        <select
          v-model="stockStatusFilter"
          class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-2 text-[12px] text-foreground focus-visible:outline-none"
          title="按质量状态筛选"
          @change="search"
        >
          <option value="">全部质量状态</option>
          <option v-for="(label, key) in STOCK_STATUS_LABEL" :key="key" :value="key">{{ label }}</option>
        </select>
        <select
          v-model="customsStatusFilter"
          class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-2 text-[12px] text-foreground focus-visible:outline-none"
          title="按监管状态筛选"
          @change="search"
        >
          <option value="">全部监管状态</option>
          <option v-for="(label, key) in CUSTOMS_STATUS_LABEL" :key="key" :value="key">{{ label }}</option>
        </select>
        <button
          class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent"
          @click="search"
        >搜索</button>
        <button
          class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-muted-foreground hover:text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent flex items-center gap-1"
          @click="reset"
        >
          <X :size="11" />重置
        </button>
        <button
          class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-primary bg-primary-soft text-[12px] text-primary font-medium hover:brightness-105 transition-all cursor-pointer flex items-center gap-1.5"
          title="按成品 SKU + 数量折算物料需求，检查库存是否满足生产"
          @click="openKitting"
        >
          <PackageCheck :size="13" />齐套检查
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
        <div v-else-if="loadError" class="flex flex-col items-center justify-center gap-2 py-16 text-[13px] text-destructive">
          <span>{{ loadError }}</span>
          <button class="h-7 px-3 rounded-[var(--radius)] border border-input text-[12px] text-foreground hover:bg-subtle cursor-pointer bg-transparent" @click="loadData">重试</button>
        </div>
        <table v-else class="w-full border-collapse">
          <thead>
            <tr v-for="hg in table.getHeaderGroups()" :key="hg.id">
              <th
                v-for="header in hg.headers"
                :key="header.id"
                class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground bg-[var(--subtle)] px-3 py-2.5 font-medium border-b border-border"
                :aria-sort="header.column.id === 'orderLockQty' && lockSort !== 'none'
                  ? (lockSort === 'asc' ? 'ascending' : 'descending') : undefined"
              >
                <button
                  v-if="header.column.id === 'orderLockQty'"
                  type="button"
                  class="inline-flex items-center gap-1 border-0 bg-transparent p-0 text-[11px] uppercase tracking-[0.04em] font-medium cursor-pointer hover:text-foreground"
                  :class="lockSort !== 'none' ? 'text-primary' : 'text-muted-foreground'"
                  :title="lockSort === 'none' ? '按锁库数量降序排序' : lockSort === 'desc' ? '当前降序，点击切换升序' : '当前升序，点击取消排序'"
                  @click="toggleLockSort"
                >
                  <FlexRender :render="header.column.columnDef.header" :props="header.getContext()" />
                  <ArrowDown v-if="lockSort === 'desc'" :size="12" />
                  <ArrowUp v-else-if="lockSort === 'asc'" :size="12" />
                  <ArrowUpDown v-else :size="12" class="opacity-55" />
                </button>
                <FlexRender v-else :render="header.column.columnDef.header" :props="header.getContext()" />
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

    <ProductDetailDrawer :open="drawerOpen" :product-id="drawerProductId" @close="drawerOpen = false" />

    <!-- 齐套检查弹窗 -->
    <div v-if="kittingOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="kittingOpen = false">
      <div class="w-[640px] max-w-full max-h-[85vh] overflow-auto rounded-[var(--radius-lg)] border border-border bg-card p-5 space-y-4">
        <div class="flex items-center justify-between">
          <h2 class="text-[15px] font-medium text-foreground">成品齐套检查</h2>
          <button class="text-muted-foreground hover:text-foreground cursor-pointer bg-transparent border-0" @click="kittingOpen = false"><X :size="16" /></button>
        </div>
        <div class="flex flex-wrap items-end gap-2">
          <label class="text-[12px] text-muted-foreground space-y-1">
            <span class="block">成品 SKU</span>
            <input v-model="kittingSku" list="kitting-skus" class="h-[var(--row-h)] w-[220px] rounded-[var(--radius)] border border-input bg-background px-2 text-[12px] text-foreground" placeholder="如 MC-FRXX-LM-054-A" @keyup.enter="runKitting" />
            <datalist id="kitting-skus">
              <option v-for="s in finishedSkus" :key="s.sku" :value="s.sku">{{ s.name }}</option>
            </datalist>
          </label>
          <label class="text-[12px] text-muted-foreground space-y-1">
            <span class="block">计划数量</span>
            <input v-model.number="kittingQty" type="number" min="1" step="1" class="h-[var(--row-h)] w-[100px] rounded-[var(--radius)] border border-input bg-background px-2 text-[12px] text-foreground" @keyup.enter="runKitting" />
          </label>
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] font-medium cursor-pointer border-0 hover:brightness-105 disabled:opacity-50" :disabled="kittingLoading" @click="runKitting">
            {{ kittingLoading ? '计算中…' : '检查齐套' }}
          </button>
        </div>
        <div class="flex flex-wrap gap-1.5">
          <button v-for="s in finishedSkus" :key="s.sku" class="px-2 py-1 rounded-full border border-border text-[11px] text-muted-foreground hover:text-foreground hover:bg-subtle cursor-pointer bg-transparent" @click="kittingSku = s.sku; runKitting()">
            {{ s.name }}（{{ s.sku }}）
          </button>
        </div>

        <p v-if="kittingError" class="text-[12px] text-destructive">{{ kittingError }}</p>

        <template v-if="kittingResult">
          <div class="rounded-[var(--radius)] border border-border bg-subtle p-3 flex flex-wrap items-center gap-x-5 gap-y-1 text-[12px]">
            <span>齐套率：<b :class="kittingResult.complete ? 'text-success' : 'text-destructive'">{{ Math.round(kittingResult.rate * 100) }}%</b>（{{ kittingResult.satisfiedLines }}/{{ kittingResult.totalLines }} 项）</span>
            <span>结论：<b :class="kittingResult.complete ? 'text-success' : 'text-destructive'">{{ kittingResult.complete ? '物料齐套，可按计划生产' : `缺 ${kittingResult.shortages.length} 项物料，暂不能齐套生产` }}</b></span>
          </div>
          <table class="w-full border-collapse text-[12px]">
            <thead>
              <tr class="text-left text-[11px] text-muted-foreground border-b border-border">
                <th class="py-1.5 pr-2">物料编码</th>
                <th class="py-1.5 pr-2">物料</th>
                <th class="py-1.5 pr-2 text-right">毛需求（含损耗）</th>
                <th class="py-1.5 pr-2 text-right">可用库存</th>
                <th class="py-1.5 pr-2 text-right">缺口</th>
                <th class="py-1.5">判定</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="l in kittingResult.lines" :key="l.materialCode" class="border-b border-border last:border-0">
                <td class="py-1.5 pr-2 font-mono-tnum text-muted-foreground">{{ l.materialCode }}</td>
                <td class="py-1.5 pr-2 text-foreground">{{ l.materialName }}</td>
                <td class="py-1.5 pr-2 text-right font-mono-tnum">{{ l.required }} {{ l.unit }}</td>
                <td class="py-1.5 pr-2 text-right font-mono-tnum">{{ l.available }} {{ l.unit }}</td>
                <td class="py-1.5 pr-2 text-right font-mono-tnum" :class="l.shortage > 0 ? 'text-destructive font-medium' : 'text-muted-foreground'">{{ l.shortage }} {{ l.unit }}</td>
                <td class="py-1.5">
                  <span class="inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium" :class="l.satisfied ? 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]' : 'bg-[color-mix(in_oklch,var(--danger)_14%,transparent)] text-[var(--danger)]'">
                    {{ l.satisfied ? '满足' : '缺料' }}
                  </span>
                </td>
              </tr>
            </tbody>
          </table>
          <p class="text-[11px] text-muted-foreground">口径：毛需求 = BOM 单机用量 × (1 + 损耗率) × 计划数量；可用库存 = 质量可用且非保税的 Quantity − LockedQuantity。缺料清单即缺口 &gt; 0 的物料项。</p>
        </template>
      </div>
    </div>

    <!-- 锁库订单下钻：订单 + 归属公司 + 销售人员 -->
    <div v-if="lockDetailOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="lockDetailOpen = false">
      <div class="w-[760px] max-w-full max-h-[85vh] overflow-auto rounded-[var(--radius-lg)] border border-border bg-card p-5 space-y-3">
        <div class="flex items-start justify-between gap-3">
          <div>
            <h2 class="text-[15px] font-medium text-foreground">锁库订单明细</h2>
            <p class="text-[11px] text-muted-foreground mt-0.5">{{ lockDetailTitle }}</p>
          </div>
          <button class="text-muted-foreground hover:text-foreground cursor-pointer bg-transparent border-0" @click="lockDetailOpen = false"><X :size="16" /></button>
        </div>
        <p v-if="lockDetailLoading" class="text-[12px] text-muted-foreground py-6 text-center">加载中…</p>
        <p v-else-if="lockDetailError" class="text-[12px] text-destructive">{{ lockDetailError }}</p>
        <template v-else-if="lockDetail">
          <div class="rounded-[var(--radius)] border border-border bg-subtle px-3 py-2 text-[12px] flex flex-wrap gap-x-6 gap-y-1">
            <span>锁库合计：<b class="font-mono-tnum text-primary">{{ lockDetail.totalQuantity }}</b> 件</span>
            <span>订单数：<b class="font-mono-tnum">{{ lockDetail.rows.length }}</b> 张</span>
            <span class="text-muted-foreground">口径：OMS 未付款/履约持有凭证，释放时间静态展示</span>
          </div>
          <table class="w-full border-collapse text-[12px]">
            <thead>
              <tr class="text-left text-[11px] text-muted-foreground border-b border-border">
                <th class="py-2 pr-2">订单号</th>
                <th class="py-2 pr-2">订单归属公司</th>
                <th class="py-2 pr-2">销售人员</th>
                <th class="py-2 pr-2">客户</th>
                <th class="py-2 pr-2 text-right">锁库数量</th>
                <th class="py-2 pr-2">释放时间</th>
                <th class="py-2">拆合分组</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="l in lockDetail.rows" :key="l.lockId" class="border-b border-border last:border-0 hover:bg-subtle">
                <td class="py-2 pr-2 font-mono-tnum font-medium">{{ l.orderNo }}</td>
                <td class="py-2 pr-2">{{ l.ownerCompany || '未知公司' }}<span v-if="l.ownerDept" class="text-[10px] text-muted-foreground ml-1">({{ l.ownerDept }})</span></td>
                <td class="py-2 pr-2">{{ l.salesName || '未知用户' }}</td>
                <td class="py-2 pr-2 text-muted-foreground">{{ l.customerName || '—' }}</td>
                <td class="py-2 pr-2 text-right font-mono-tnum">{{ l.quantity }}</td>
                <td class="py-2 pr-2 font-mono-tnum">{{ l.expiresAt ? fmtDateTime(l.expiresAt) : '履约持有' }}</td>
                <td class="py-2 font-mono-tnum text-muted-foreground">{{ l.groupNo || '—' }}</td>
              </tr>
              <tr v-if="!lockDetail.rows.length">
                <td colspan="7" class="text-center py-8 text-[12px] text-muted-foreground">该 SKU / 仓库暂无持有中的锁库订单</td>
              </tr>
            </tbody>
          </table>
        </template>
        <p v-else class="text-[12px] text-muted-foreground py-6 text-center">OMS 锁库服务暂不可达，请确认 OMS 服务已启动后重试</p>
        <div class="flex justify-end">
          <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="lockDetailOpen = false">关闭</button>
        </div>
      </div>
    </div>
  </div>
</template>
