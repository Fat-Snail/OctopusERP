<script setup lang="ts">
import { ref, computed, h, onMounted, onActivated, onUnmounted } from 'vue'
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
import { getWorkOrderList, getWorkOrderById } from '@/api/workorder'
import type { WorkOrderListRow, WorkOrderStatus, WorkOrderDetail } from '@/api/workorder/types'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useCustomFilter } from '@/composables/useCustomFilter'
import { WORK_ORDER_FIELDS } from '@/lib/mesFilterFields'
import type { FilterGroup } from '@/lib/filterRules'
import UserBadge from '@/components/app/UserBadge.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'

const rows = ref<WorkOrderListRow[]>([])
const detailOpen = ref(false)
const detailProductId = ref<number | null>(null)
function openProduct(id: number | null | undefined) {
  detailProductId.value = id ?? null
  detailOpen.value = true
}
const total = ref(0)
const loading = ref(false)
const pageNum = ref(1)
const pageSize = 20

const route = useRoute()
const statusFilter = ref<WorkOrderStatus | ''>('')
const keyword = ref(typeof route.query.keyword === 'string' ? route.query.keyword : '')

const filter = useCustomFilter({ pageKey: 'mes-work-orders', tabPath: '/work-order', onChanged: () => { pageNum.value = 1; void loadData() } })

async function loadData() {
  loading.value = true
  try {
    const result = await getWorkOrderList({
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
  const res = await getWorkOrderList({ pageNum: 1, pageSize: 1, rules })
  return res.total
}

onActivated(loadData)

function search() { pageNum.value = 1; loadData() }
function reset() { statusFilter.value = ''; keyword.value = ''; pageNum.value = 1; loadData() }

// ── 工序报工详情弹窗 ────────────────────────────────────────────
const processOpen = ref(false)
const processLoading = ref(false)
const processError = ref('')
const processDetail = ref<WorkOrderDetail | null>(null)

async function openProcessDetail(id: number) {
  processOpen.value = true
  processLoading.value = true
  processError.value = ''
  processDetail.value = null
  try {
    processDetail.value = await getWorkOrderById(id)
  } catch {
    processError.value = '工单详情加载失败'
  } finally {
    processLoading.value = false
  }
}

const processStatusLabel: Record<string, string> = {
  pending: '待开始', in_progress: '进行中', completed: '已完成', cancelled: '已取消',
  scheduled: '已排产待开工',
}
function fmtTime(v?: string | null) {
  return v ? v.slice(0, 16).replace('T', ' ') : '—'
}

onMounted(loadData)

const STORAGE_KEY = 'mes-workorder-list-cols-v1'
interface ColDef { key: string; label: string; defaultOn: boolean }
const ALL_COL_DEFS: ColDef[] = [
  { key: 'plannedStartDate', label: '计划开始', defaultOn: true },
  { key: 'plannedEndDate',   label: '计划完成', defaultOn: true },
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

function statusBadgeClass(status: WorkOrderStatus): string {
  if (status === 'completed') return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
  if (status === 'in_progress') return 'bg-primary-soft text-[var(--primary-soft-fg)]'
  if (status === 'scheduled') return 'bg-[color-mix(in_oklch,var(--info,var(--primary))_14%,transparent)] text-[var(--primary)]'
  if (status === 'draft') return 'bg-[color-mix(in_oklch,var(--warning)_18%,transparent)] text-[var(--warning)]'
  return 'bg-muted text-muted-foreground'
}

const statusLabel: Record<WorkOrderStatus, string> = {
  draft: '草稿',
  scheduled: '已排产待开工',
  in_progress: '生产中',
  completed: '已完成',
  cancelled: '已取消',
}

const columnHelper = createColumnHelper<typeof features, WorkOrderListRow>()
const columns = columnHelper.columns([
  columnHelper.accessor('workOrderCode', {
    id: 'workOrderCode',
    header: '工单号',
    cell: info => h('span', { class: 'font-mono-tnum text-[11px]' }, info.getValue()),
    enableHiding: false,
  }),
  columnHelper.accessor('productName', {
    id: 'productName',
    header: '商品',
    cell: info => {
      const row = info.row.original
      return h('button', {
        class: 'font-medium text-primary hover:underline cursor-pointer bg-transparent border-0 p-0 text-left',
        title: '查看 PLM 商品详情',
        onClick: () => openProduct(row.plmProductId),
      }, info.getValue())
    },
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
  columnHelper.accessor('plannedQuantity', {
    id: 'plannedQuantity',
    header: '计划数量',
    cell: info => h('span', { class: 'font-mono-tnum text-right' }, info.getValue()),
    enableHiding: false,
  }),
  columnHelper.accessor('completedQuantity', {
    id: 'completedQuantity',
    header: '完成数量',
    cell: info => h('span', { class: 'font-mono-tnum text-right' }, info.getValue()),
    enableHiding: false,
  }),
  columnHelper.accessor('plannedStartDate', {
    id: 'plannedStartDate',
    header: '计划开始',
    cell: info => h('span', { class: 'text-muted-foreground' }, info.getValue() ? info.getValue()!.slice(0, 10) : '—'),
  }),
  columnHelper.accessor('plannedEndDate', {
    id: 'plannedEndDate',
    header: '计划完成',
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
  columnHelper.accessor('workOrderId', {
    id: 'actions',
    header: '工序报工',
    cell: info => h('button', {
      class: 'inline-flex items-center gap-1 px-2 py-0.5 rounded-[var(--radius)] border border-input text-[11px] text-primary hover:bg-subtle cursor-pointer bg-transparent',
      title: '查看工序报工详情',
      onClick: () => openProcessDetail(info.row.original.workOrderId),
    }, '查看工序'),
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
    <PageHeader title="工单管理" :sub="`共 ${total} 条工单`">
      <template #actions>
        <button
          class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
        >
          <Plus :size="13" />
          新建工单
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="filter" :fields="WORK_ORDER_FIELDS" :count-matches="countMatches" />
      <!-- Filter bar -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] px-3 py-2.5 flex items-center gap-2 flex-wrap">
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground pointer-events-none" />
          <input
            v-model="keyword"
            placeholder="搜索工单号/商品名称/SKU..."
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
          <option value="draft">草稿</option>
          <option value="scheduled">已排产待开工</option>
          <option value="in_progress">生产中</option>
          <option value="completed">已完成</option>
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

      <ProductDetailDrawer
        :open="detailOpen"
        :product-id="detailProductId"
        @close="detailOpen = false"
      />

      <!-- 工单工序报工详情 -->
      <div v-if="processOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="processOpen = false">
        <div class="w-[760px] max-w-full max-h-[85vh] overflow-auto rounded-[var(--radius-lg)] border border-border bg-card p-5 space-y-4">
          <div class="flex items-center justify-between">
            <h2 class="text-[15px] font-medium text-foreground">
              工单工序报工<span v-if="processDetail"> · {{ processDetail.workOrderCode }}</span>
            </h2>
            <button class="text-muted-foreground hover:text-foreground cursor-pointer bg-transparent border-0" @click="processOpen = false"><X :size="16" /></button>
          </div>
          <div v-if="processLoading" class="py-8 text-center text-[12px] text-muted-foreground">加载中…</div>
          <p v-else-if="processError" class="text-[12px] text-destructive">{{ processError }}</p>
          <template v-else-if="processDetail">
            <div class="rounded-[var(--radius)] border border-border bg-subtle p-3 grid grid-cols-2 gap-x-6 gap-y-1 text-[12px]">
              <div><span class="text-muted-foreground">商品：</span>{{ processDetail.productName }}</div>
              <div><span class="text-muted-foreground">状态：</span>{{ ({ draft: '草稿', scheduled: '已排产待开工', in_progress: '生产中', completed: '已完成', cancelled: '已取消' } as Record<string, string>)[processDetail.status] || processDetail.status }}</div>
              <div><span class="text-muted-foreground">计划数量：</span>{{ processDetail.plannedQuantity }} / 完工 {{ processDetail.completedQuantity }}</div>
              <div><span class="text-muted-foreground">计划起止：</span>{{ fmtTime(processDetail.plannedStartDate) }} → {{ fmtTime(processDetail.plannedEndDate) }}</div>
            </div>
            <table class="w-full border-collapse text-[12px]">
              <thead>
                <tr class="text-left text-[11px] text-muted-foreground border-b border-border">
                  <th class="py-1.5 pr-2">序</th>
                  <th class="py-1.5 pr-2">工序</th>
                  <th class="py-1.5 pr-2">工作中心</th>
                  <th class="py-1.5 pr-2">状态</th>
                  <th class="py-1.5 pr-2 text-right">合格</th>
                  <th class="py-1.5 pr-2 text-right">不良</th>
                  <th class="py-1.5 pr-2 text-right">返工</th>
                  <th class="py-1.5 pr-2">操作工</th>
                  <th class="py-1.5 pr-2 text-right">停机(min)</th>
                  <th class="py-1.5">开始 → 完成</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="p in processDetail.processes" :key="p.processId" class="border-b border-border last:border-0">
                  <td class="py-1.5 pr-2 font-mono-tnum text-muted-foreground">{{ p.stepOrder ?? p.processOrder ?? '—' }}</td>
                  <td class="py-1.5 pr-2 text-foreground font-medium">{{ p.processName }}</td>
                  <td class="py-1.5 pr-2 text-muted-foreground">{{ p.workCenter || '—' }}</td>
                  <td class="py-1.5 pr-2">{{ processStatusLabel[p.status] || p.status }}</td>
                  <td class="py-1.5 pr-2 text-right font-mono-tnum">{{ p.qualifiedQty ?? '—' }}</td>
                  <td class="py-1.5 pr-2 text-right font-mono-tnum">{{ p.defectQty ?? '—' }}</td>
                  <td class="py-1.5 pr-2 text-right font-mono-tnum">{{ p.reworkQty ?? '—' }}</td>
                  <td class="py-1.5 pr-2">{{ p.operatorName || '—' }}</td>
                  <td class="py-1.5 pr-2 text-right font-mono-tnum">{{ p.downtimeMinutes ?? 0 }}<span v-if="p.downtimeReason" class="ml-1 text-[10px] text-muted-foreground">({{ p.downtimeReason }})</span></td>
                  <td class="py-1.5 font-mono-tnum text-[11px] text-muted-foreground">{{ fmtTime(p.startedAt) }} → {{ fmtTime(p.finishedAt ?? p.completedAt) }}</td>
                </tr>
                <tr v-if="!processDetail.processes?.length">
                  <td colspan="10" class="py-8 text-center text-[12px] text-muted-foreground">暂无工序报工记录</td>
                </tr>
              </tbody>
            </table>
          </template>
        </div>
      </div>
    </div>
  </div>
</template>
