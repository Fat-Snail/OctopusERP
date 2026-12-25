<script setup lang="ts">
import { ref, computed, h, watch, onMounted, onActivated, onUnmounted } from 'vue'
import {
  useTable,
  coreFeatures,
  columnVisibilityFeature,
  createColumnHelper,
  FlexRender,
} from '@tanstack/vue-table'
import type { ColumnVisibilityState } from '@tanstack/vue-table'

const features = { ...coreFeatures, columnVisibilityFeature }
import { Search, X, Settings2, Eye, SlidersHorizontal } from '@lucide/vue'
import { useRouter } from 'vue-router'
import { getQuoteList } from '@/api/quote'
import type { QuoteListRow, QuoteStatus } from '@/api/quote/types'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterDrawer from '@/components/app/CustomFilterDrawer.vue'
import { createViewStore, describeRule, isCompleteRule, type FilterField, type FilterGroup, type SavedView } from '@/lib/filterRules'
import { useUserStore } from '@/store/modules/user'
import { useWorkspaceTabs } from '@/composables/useWorkspaceTabs'
import { useToast } from '@/composables/useToast'

const router = useRouter()
const userStore = useUserStore()
const { markDirty } = useWorkspaceTabs()
const { toast } = useToast()
const viewStore = createViewStore(localStorage, userStore.user?.sub || userStore.email || '')
const savedViews = ref<SavedView[]>([])
const activeViewId = ref('all')

function reloadViews() {
  savedViews.value = viewStore.load('crm-quote', 'personal')
}

const QUOTE_FIELDS: FilterField[] = [
  { key: 'quoteCode', label: '报价单编码', type: 'text' },
  { key: 'customerName', label: '客户', type: 'text', operators: ['eq', 'neq', 'contains', 'notContains', 'isEmpty', 'isNotEmpty'] },
  { key: 'inquiryCode', label: '询盘关联', type: 'text', operators: ['eq', 'neq', 'contains', 'notContains', 'isEmpty', 'isNotEmpty'] },
  { key: 'status', label: '状态', type: 'enum', options: [
    { value: 'draft', label: '草稿' },
    { value: 'active', label: '已激活' },
    { value: 'superseded', label: '已取代' },
    { value: 'closed', label: '已关闭' },
  ] },
  { key: 'approvalStatus', label: '审批状态', type: 'enum', options: [
    { value: 'none', label: '未提交' },
    { value: 'auto_passed', label: '自动通过' },
    { value: 'pending', label: '待审批' },
    { value: 'approved', label: '已通过' },
    { value: 'rejected', label: '已驳回' },
  ] },
  { key: 'revisionNo', label: '版本', type: 'number' },
  { key: 'totalAmount', label: '金额', type: 'number' },
  { key: 'currency', label: '币种', type: 'text' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

const rows = ref<QuoteListRow[]>([])
const total = ref(0)
const loading = ref(false)
const pageNum = ref(1)
const pageSize = 20

const keyword = ref('')
const statusFilter = ref<QuoteStatus | ''>('')
const filterGroup = ref<FilterGroup>({ logic: 'AND', rules: [] })
const drawerOpen = ref(false)
const activeRules = computed(() => filterGroup.value.rules.filter(isCompleteRule))
const previewRows = computed(() => rows.value as unknown as Record<string, unknown>[])

async function loadData() {
  loading.value = true
  try {
    const result = await getQuoteList({
      pageNum: pageNum.value,
      pageSize,
      keyword: keyword.value || undefined,
      status: statusFilter.value || undefined,
      rules: activeRules.value.length ? JSON.stringify(filterGroup.value) : undefined,
    })
    rows.value = result.rows
    total.value = result.total
  } catch {
    rows.value = []
  } finally {
    loading.value = false
  }
}

function search() { pageNum.value = 1; loadData() }
function reset() {
  keyword.value = ''
  statusFilter.value = ''
  filterGroup.value = { logic: 'AND', rules: [] }
  activeViewId.value = 'all'
  pageNum.value = 1
  loadData()
}
function applyFilter(group: FilterGroup, viewId = 'custom') {
  filterGroup.value = group
  activeViewId.value = viewId
  pageNum.value = 1
  loadData()
}
function applyView(view: SavedView) {
  applyFilter({ logic: view.group.logic, rules: view.group.rules.map(r => ({ ...r })) }, view.id)
  toast(`已套用视图「${view.name}」`)
}
function removeRule(id: string) {
  filterGroup.value = { ...filterGroup.value, rules: filterGroup.value.rules.filter(r => r.id !== id) }
  activeViewId.value = 'custom'
  pageNum.value = 1
  loadData()
}
async function countMatches(group: FilterGroup): Promise<number> {
  const result = await getQuoteList({
    pageNum: 1,
    pageSize: 1,
    keyword: keyword.value || undefined,
    status: statusFilter.value || undefined,
    rules: group.rules.length ? JSON.stringify(group) : undefined,
  })
  return result.total
}

watch(activeRules, rules => markDirty('/quote', rules.length > 0), { immediate: true })

// KeepAlive 首次挂载及切回本页签时刷新数据，筛选条件与草稿仍在
onActivated(() => { reloadViews(); loadData() })

const STORAGE_KEY = 'crm-quote-list-cols-v1'
interface ColDef { key: string; label: string; defaultOn: boolean }
const ALL_COL_DEFS: ColDef[] = [
  { key: 'inquiryCode', label: '询盘关联', defaultOn: false },
  { key: 'status',      label: '状态',    defaultOn: true },
  { key: 'totalAmount', label: '金额',    defaultOn: true },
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

const statusLabel: Record<QuoteStatus, string> = {
  draft: '草稿',
  active: '已激活',
  superseded: '已取代',
  closed: '已关闭',
}

function statusBadgeClass(status: QuoteStatus): string {
  if (status === 'draft') return 'bg-muted text-muted-foreground'
  if (status === 'active') return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
  if (status === 'superseded') return 'bg-[color-mix(in_oklch,var(--warning)_18%,transparent)] text-[var(--warning)]'
  return 'bg-[color-mix(in_oklch,var(--danger)_14%,transparent)] text-[var(--danger)]'
}

function openQuote(id: number) {
  router.push(`/quote/${id}`)
}

const columnHelper = createColumnHelper<typeof features, QuoteListRow>()
const columns = columnHelper.columns([
  columnHelper.accessor('quoteCode', {
    id: 'quoteCode',
    header: '报价单编码',
    cell: info => h('span', { class: 'font-mono-tnum text-[11px] text-muted-foreground' }, info.getValue()),
    enableHiding: false,
  }),
  columnHelper.accessor('inquiryCode', {
    id: 'inquiryCode',
    header: '询盘关联',
    cell: info => h('span', { class: 'font-mono-tnum text-[11px] text-muted-foreground' }, info.getValue() ?? '—'),
  }),
  columnHelper.accessor('customerName', {
    id: 'customerName',
    header: '客户',
    cell: info => h('span', { class: 'text-foreground' }, info.getValue()),
    enableHiding: false,
  }),
  columnHelper.accessor('totalAmount', {
    id: 'totalAmount',
    header: '金额',
    cell: info => {
      const row = info.row.original
      const formatted = new Intl.NumberFormat('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(info.getValue())
      return h('span', { class: 'font-mono-tnum text-right' }, `${row.currency} ${formatted}`)
    },
  }),
  columnHelper.accessor('revisionNo', {
    id: 'revisionNo',
    header: '版本',
    cell: info => h('span', { class: 'font-mono-tnum text-[11px] text-muted-foreground' }, `R${info.getValue()}`),
  }),
  columnHelper.accessor('status', {
    id: 'status',
    header: '状态',
    cell: info => h(
      'span',
      { class: `inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium ${statusBadgeClass(info.getValue())}` },
      statusLabel[info.getValue()]
    ),
  }),
  columnHelper.display({
    id: 'actions',
    header: '操作',
    enableHiding: false,
    cell: ({ row }) => h('button', {
      class: 'text-[11px] px-2 py-0.5 bg-primary text-primary-foreground rounded cursor-pointer border-0 hover:brightness-105 inline-flex items-center gap-1',
      onClick: (e: MouseEvent) => { e.stopPropagation(); openQuote(row.original.quoteId) },
    }, [h(Eye, { size: 11 }), '查看']),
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

const STATUS_TABS: { value: QuoteStatus | ''; label: string }[] = [
  { value: '', label: '全部' },
  { value: 'draft', label: '草稿' },
  { value: 'active', label: '已激活' },
  { value: 'superseded', label: '已取代' },
  { value: 'closed', label: '已关闭' },
]

const totalPages = computed(() => Math.ceil(total.value / pageSize))
</script>

<template>
  <div>
    <PageHeader
      title="报价管理"
      system-badge="CRM"
      :sub="`共 ${total} 条报价单`"
      summary="询盘 → 报价 → 合同 → 回款，支持版本链与自定义筛选视图"
      :meta="`系统：CRM · 账号：${userStore.userName || userStore.email || '当前用户'} · 数据范围由服务端身份上下文决定`"
    />

    <div class="p-5 space-y-3">
      <!-- Saved views bar -->
      <div class="flex items-center gap-1.5 flex-wrap">
        <button
          :class="['h-7 px-2.5 rounded-[var(--radius)] border text-[11.5px] cursor-pointer', activeViewId === 'all' ? 'bg-primary-soft border-primary/30 text-primary-soft-fg font-medium' : 'bg-card border-border text-muted-foreground hover:text-foreground']"
          @click="applyFilter({ logic: 'AND', rules: [] }, 'all')"
        >默认全部</button>
        <button
          v-for="v in savedViews"
          :key="v.id"
          :class="['h-7 px-2.5 rounded-[var(--radius)] border text-[11.5px] cursor-pointer', activeViewId === v.id ? 'bg-primary-soft border-primary/30 text-primary-soft-fg font-medium' : 'bg-card border-border text-muted-foreground hover:text-foreground']"
          @click="applyView(v)"
        >{{ v.name }}</button>
        <button class="h-7 px-2 text-[11px] text-primary hover:underline cursor-pointer border-0 bg-transparent" @click="drawerOpen = true">+ 管理自定义视图</button>
      </div>

      <!-- Search bar -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] px-3 py-2.5 flex items-center gap-2 flex-wrap">
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground pointer-events-none" />
          <input
            v-model="keyword"
            placeholder="搜索客户或报价..."
            class="h-[var(--row-h)] pl-7 pr-3 w-[200px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            @keyup.enter="search"
          />
        </div>
        <div class="flex items-center rounded-[var(--radius)] border border-input bg-card p-0.5">
          <button
            v-for="s in STATUS_TABS"
            :key="s.value"
            :class="['h-[calc(var(--row-h)-4px)] px-2.5 rounded-[var(--radius-sm)] text-[11.5px] cursor-pointer border-0', statusFilter === s.value ? 'bg-primary-soft text-primary-soft-fg font-medium' : 'bg-transparent text-muted-foreground hover:text-foreground']"
            @click="statusFilter = s.value; search()"
          >{{ s.label }}</button>
        </div>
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

        <!-- Custom filter -->
        <button
          class="ml-auto h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent flex items-center gap-1.5"
          :class="activeRules.length ? 'border-primary text-primary-soft-fg bg-primary-soft' : ''"
          @click="drawerOpen = true"
        >
          <SlidersHorizontal :size="13" />自定义筛选
          <span v-if="activeRules.length" class="px-1.5 rounded-full bg-primary text-primary-foreground text-[10px] font-mono-tnum">{{ activeRules.length }}</span>
        </button>

        <!-- Column picker -->
        <div class="relative" data-col-picker>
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

      <!-- Active custom filter chips -->
      <div v-if="activeRules.length" class="flex items-center gap-1.5 flex-wrap px-1 text-[11px]">
        <span class="text-muted-foreground">{{ filterGroup.logic === 'OR' ? '满足任一' : '满足全部' }}</span>
        <span
          v-for="rule in activeRules"
          :key="rule.id"
          class="inline-flex items-center gap-1 h-6 pl-2 pr-1 rounded-[var(--radius)] border border-primary/30 bg-primary-soft text-primary-soft-fg"
        >
          {{ describeRule(rule, QUOTE_FIELDS) }}
          <button class="w-4 h-4 flex items-center justify-center rounded hover:bg-foreground/10 cursor-pointer border-0 bg-transparent p-0" title="移除条件" @click="removeRule(rule.id)">
            <X :size="10" />
          </button>
        </span>
        <button class="text-primary hover:underline cursor-pointer border-0 bg-transparent" @click="drawerOpen = true">编辑条件</button>
        <button class="text-muted-foreground hover:text-foreground cursor-pointer border-0 bg-transparent" @click="reset">清除筛选</button>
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
              class="border-b border-border last:border-0 hover:bg-[var(--subtle)] transition-colors cursor-pointer"
              @click="openQuote(row.original.quoteId)"
            >
              <td v-for="cell in row.getVisibleCells()" :key="cell.id" class="px-3 py-2.5 text-[12px] text-foreground">
                <FlexRender :render="cell.column.columnDef.cell" :props="cell.getContext()" />
              </td>
            </tr>
            <tr v-if="rows.length === 0">
              <td :colspan="table.getVisibleFlatColumns().length" class="text-center py-12 text-[13px] text-muted-foreground">暂无报价数据</td>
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

    <CustomFilterDrawer
      v-model:open="drawerOpen"
      :fields="QUOTE_FIELDS"
      page-key="crm-quote"
      :group="filterGroup"
      :store="viewStore"
      :preview-rows="previewRows"
      :count-matches="countMatches"
      @apply="applyFilter"
      @views-changed="reloadViews"
    />
  </div>
</template>
