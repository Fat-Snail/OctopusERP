<script setup lang="ts">
import { ref, computed, h, onMounted, onActivated, onUnmounted } from 'vue'
import {
  useTable,
  coreFeatures,
  columnVisibilityFeature,
  createColumnHelper,
  FlexRender,
} from '@tanstack/vue-table'
import type { ColumnVisibilityState } from '@tanstack/vue-table'

const features = { ...coreFeatures, columnVisibilityFeature }
import { Plus, Pencil, Trash2, Search, X, Settings2, Check, Undo2, Eye, ShieldAlert } from '@lucide/vue'
import {
  getCustomerList, createCustomer, updateCustomer, deleteCustomer,
  checkDuplicate, claimCustomer, releaseCustomer, revealContact, addFollowUp,
} from '@/api/customer'
import type {
  CustomerListRow, CreateCustomerRequest, CustomerLevel, CustomerStatus,
  CustomerType, CustomerSource, CustomerModel, CustomerScope, LifecycleStage,
  OwnershipType, PrivacyLevel, ContactRow, DuplicateHint,
} from '@/api/customer/types'
import {
  customerTypeLabel, customerSourceLabel, customerModelLabel,
  ownershipLabel, stageLabel,
} from '@/api/customer/types'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useCustomFilter } from '@/composables/useCustomFilter'
import { CUSTOMER_FIELDS } from '@/lib/crmFilterFields'
import type { FilterGroup } from '@/lib/filterRules'
import { useCrmPermsStore } from '@/store/modules/crmPerms'

// 客户档案维护属于 crm:customer:manage（业务岗）；后端已同步标注权限。
const perms = useCrmPermsStore()

// ── Table data ────────────────────────────────────────────────────────────────
const rows = ref<CustomerListRow[]>([])
const total = ref(0)
const loading = ref(false)
const pageNum = ref(1)
const pageSize = 20

// ── Filters ───────────────────────────────────────────────────────────────────
const keyword = ref('')
const levelFilter = ref<CustomerLevel | ''>('')
const statusFilter = ref<CustomerStatus | ''>('')
const scopeFilter = ref<CustomerScope>('all')
const stageFilter = ref<LifecycleStage | ''>('')

async function loadData() {
  loading.value = true
  try {
    const result = await getCustomerList({
      pageNum: pageNum.value,
      pageSize,
      keyword: keyword.value || undefined,
      level: levelFilter.value || undefined,
      status: statusFilter.value || undefined,
      scope: scopeFilter.value,
      stage: stageFilter.value || undefined,
      rules: cf.rulesParam.value,
    })
    rows.value = result.rows
    total.value = result.total
  } catch {
    rows.value = []
  } finally {
    loading.value = false
  }
}

const cf = useCustomFilter({
  pageKey: 'crm-customer',
  tabPath: '/customer',
  onChanged: () => { pageNum.value = 1; void loadData() },
})

async function countMatches(group: FilterGroup): Promise<number> {
  const result = await getCustomerList({
    pageNum: 1,
    pageSize: 1,
    keyword: keyword.value || undefined,
    level: levelFilter.value || undefined,
    status: statusFilter.value || undefined,
    scope: scopeFilter.value,
    stage: stageFilter.value || undefined,
    rules: group.rules.length ? JSON.stringify(group) : undefined,
  })
  return result.total
}

function search() { pageNum.value = 1; loadData() }
function reset() {
  keyword.value = ''
  levelFilter.value = ''
  statusFilter.value = ''
  scopeFilter.value = 'all'
  stageFilter.value = ''
  cf.reset()
}

onActivated(() => { cf.refreshViews(); void loadData() })

// ── Column customization ──────────────────────────────────────────────────────
const STORAGE_KEY = 'crm-customer-list-cols-v4'
interface ColDef { key: string; label: string; defaultOn: boolean }
const ALL_COL_DEFS: ColDef[] = [
  { key: 'customerCode', label: '客户编码', defaultOn: true },
  { key: 'industryType',  label: '行业',     defaultOn: true },
  { key: 'customerType',  label: '客户类型', defaultOn: true },
  { key: 'ownershipType', label: '归属',     defaultOn: true },
  { key: 'ownerName',     label: '负责人',   defaultOn: true },
  { key: 'lifecycleStage',label: '阶段',     defaultOn: true },
  { key: 'primaryContact',label: '主要联系人', defaultOn: true },
  { key: 'protectionUntil',label:'保护期至', defaultOn: false },
  { key: 'sourceChannel', label: '来源渠道', defaultOn: true },
  { key: 'businessModel', label: '业务模式', defaultOn: true },
  { key: 'level',         label: '等级',     defaultOn: true },
  { key: 'status',        label: '状态',     defaultOn: true },
  { key: 'createdAt',     label: '创建时间', defaultOn: false },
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

// ── Badge helpers ──────────────────────────────────────────────────────────────
function levelBadgeClass(level: CustomerLevel): string {
  if (level === 'A') return 'bg-primary-soft text-[var(--primary-soft-fg)]'
  if (level === 'B') return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
  return 'bg-muted text-muted-foreground'
}
function statusBadgeClass(status: CustomerStatus): string {
  if (status === 'active') return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
  if (status === 'prospect') return 'bg-[color-mix(in_oklch,var(--warning)_18%,transparent)] text-[var(--warning)]'
  return 'bg-muted text-muted-foreground'
}
const statusLabel: Record<CustomerStatus, string> = { active: '活跃', prospect: '潜在', inactive: '停用' }

function ownershipBadgeClass(o: OwnershipType): string {
  if (o === 'pool') return 'bg-[color-mix(in_oklch,var(--warning)_18%,transparent)] text-[var(--warning)]'
  if (o === 'private') return 'bg-primary-soft text-[var(--primary-soft-fg)]'
  return 'bg-muted text-muted-foreground'
}
function stageBadgeClass(s: LifecycleStage): string {
  if (s === 'won') return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
  if (s === 'qualified') return 'bg-primary-soft text-[var(--primary-soft-fg)]'
  if (s === 'pool') return 'bg-[color-mix(in_oklch,var(--warning)_18%,transparent)] text-[var(--warning)]'
  return 'bg-muted text-muted-foreground'
}

function fmtDate(v: string) {
  return v ? new Date(v).toLocaleDateString('zh-CN') : '—'
}

// ── TanStack Table ─────────────────────────────────────────────────────────────
const columnHelper = createColumnHelper<typeof features, CustomerListRow>()
const columns = columnHelper.columns([
  columnHelper.accessor('customerCode', {
    id: 'customerCode',
    header: '客户编码',
    cell: info => h('span', { class: 'font-mono-tnum text-[11px] text-muted-foreground' }, info.getValue()),
  }),
  columnHelper.accessor('customerName', {
    id: 'customerName',
    header: '客户名称',
    cell: info => h('span', { class: 'font-medium text-foreground' }, info.getValue()),
    enableHiding: false,
  }),
  columnHelper.accessor('industryType', {
    id: 'industryType',
    header: '行业',
    cell: info => h('span', { class: 'text-muted-foreground' }, info.getValue() ?? '—'),
  }),
  columnHelper.accessor('customerType', {
    id: 'customerType',
    header: '客户类型',
    cell: info => {
      const t = info.getValue() as CustomerType | null
      return h('span', { class: 'text-[11px] text-muted-foreground' }, t ? customerTypeLabel[t] ?? t : '—')
    },
  }),
  columnHelper.accessor('ownershipType', {
    id: 'ownershipType',
    header: '归属',
    cell: info => {
      const o = info.getValue() as OwnershipType
      return h('span', { class: `inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium ${ownershipBadgeClass(o)}` }, ownershipLabel[o] ?? o)
    },
  }),
  columnHelper.accessor('ownerName', {
    id: 'ownerName',
    header: '负责人',
    cell: info => h('span', { class: 'text-[11px] text-muted-foreground' }, info.getValue() ?? '—'),
  }),
  columnHelper.accessor('lifecycleStage', {
    id: 'lifecycleStage',
    header: '阶段',
    cell: info => {
      const s = info.getValue() as LifecycleStage
      return h('span', { class: `inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium ${stageBadgeClass(s)}` }, stageLabel[s] ?? s)
    },
  }),
  columnHelper.display({
    id: 'primaryContact',
    header: '主要联系人',
    cell: ({ row }) => {
      const r = row.original
      if (!r.primaryContactId) return h('span', { class: 'text-[11px] text-muted-foreground' }, '—')
      return h('button', {
        class: 'text-[11px] text-primary hover:underline cursor-pointer border-0 bg-transparent p-0',
        title: '查看需填写理由并留痕',
        onClick: () => handleReveal(r),
      }, `${r.primaryContactName ?? ''} ${r.primaryPhoneMasked ?? ''}`)
    },
  }),
  columnHelper.accessor('protectionUntil', {
    id: 'protectionUntil',
    header: '保护期至',
    cell: info => h('span', { class: 'text-[11px] text-muted-foreground' }, info.getValue() ? fmtDate(info.getValue()!) : '—'),
  }),
  columnHelper.accessor('sourceChannel', {
    id: 'sourceChannel',
    header: '来源渠道',
    cell: info => {
      const s = info.getValue() as CustomerSource | null
      return h('span', { class: 'text-[11px] text-muted-foreground' }, s ? customerSourceLabel[s] ?? s : '—')
    },
  }),
  columnHelper.accessor('businessModel', {
    id: 'businessModel',
    header: '业务模式',
    cell: info => {
      const m = info.getValue() as CustomerModel | null
      return h('span', { class: 'text-[11px] text-muted-foreground' }, m ? customerModelLabel[m] ?? m : '—')
    },
  }),
  columnHelper.accessor('level', {
    id: 'level',
    header: '等级',
    cell: info => h('span', {
      class: `inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium ${levelBadgeClass(info.getValue())}`,
    }, info.getValue()),
  }),
  columnHelper.accessor('status', {
    id: 'status',
    header: '状态',
    cell: info => h('span', {
      class: `inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium ${statusBadgeClass(info.getValue())}`,
    }, statusLabel[info.getValue()]),
  }),
  columnHelper.accessor('createdAt', {
    id: 'createdAt',
    header: '创建时间',
    cell: info => h('span', { class: 'text-[11px] text-muted-foreground' }, fmtDate(info.getValue())),
  }),
  columnHelper.display({
    id: 'actions',
    header: '操作',
    enableHiding: false,
    cell: ({ row }) => h('div', { class: 'flex items-center gap-2' },
      perms.hasPerm('crm:customer:manage')
        ? [
            ...(row.original.canClaim ? [h('button', {
              class: 'p-1 rounded text-primary hover:bg-[var(--subtle)] transition-colors cursor-pointer border-0 bg-transparent',
              title: '领取公海客户',
              onClick: (e: MouseEvent) => { e.stopPropagation(); handleClaim(row.original) },
            }, [h(Check, { size: 13 })])] : []),
            ...(row.original.isMine ? [h('button', {
              class: 'p-1 rounded text-muted-foreground hover:text-danger hover:bg-[var(--subtle)] transition-colors cursor-pointer border-0 bg-transparent',
              title: '退回公海',
              onClick: (e: MouseEvent) => { e.stopPropagation(); handleRelease(row.original) },
            }, [h(Undo2, { size: 13 })])] : []),
            h('button', {
              class: 'px-1.5 py-1 rounded text-[11px] text-muted-foreground hover:text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer border-0 bg-transparent',
              title: '登记跟进（系统留痕，计入有效跟进）',
              onClick: (e: MouseEvent) => { e.stopPropagation(); openFollowDialog(row.original) },
            }, '跟进'),
            h('button', {
              class: 'p-1 rounded text-muted-foreground hover:text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer border-0 bg-transparent',
              title: '编辑',
              onClick: (e: MouseEvent) => { e.stopPropagation(); openEditDialog(row.original) },
            }, [h(Pencil, { size: 13 })]),
            h('button', {
              class: 'p-1 rounded text-muted-foreground hover:text-danger hover:bg-[var(--subtle)] transition-colors cursor-pointer border-0 bg-transparent',
              title: '删除',
              onClick: (e: MouseEvent) => { e.stopPropagation(); handleDelete(row.original.customerId) },
            }, [h(Trash2, { size: 13 })]),
          ]
        : []),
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

// ── Pagination ─────────────────────────────────────────────────────────────────
const totalPages = computed(() => Math.ceil(total.value / pageSize))

// ── Dialog ─────────────────────────────────────────────────────────────────────
const dialogOpen = ref(false)
const editingId = ref<number | null>(null)
const form = ref<CreateCustomerRequest>({
  customerName: '', industryType: '', level: 'B', status: 'prospect',
  address: '', remark: '', customerType: 'customer', lifecycleStage: 'prospect', privacyLevel: 'restricted',
})

function openCreateDialog() {
  editingId.value = null
  form.value = {
    customerName: '', industryType: '', level: 'B', status: 'prospect',
    address: '', remark: '', customerType: 'customer', lifecycleStage: 'prospect', privacyLevel: 'restricted',
  }
  dialogOpen.value = true
}
function openEditDialog(row: CustomerListRow) {
  editingId.value = row.customerId
  form.value = {
    customerName: row.customerName, industryType: row.industryType ?? '', level: row.level, status: row.status,
    customerType: row.customerType ?? 'customer', lifecycleStage: row.lifecycleStage, privacyLevel: row.privacyLevel,
  }
  dialogOpen.value = true
}
function closeDialog() { dialogOpen.value = false }

async function handleSubmit() {
  if (!form.value.customerName.trim()) return
  try {
    const dup = await checkDuplicate({ name: form.value.customerName.trim() })
    if (dup.length && !confirm(dup.map(d => d.message).join('；') + '\n仍要继续新建吗？')) return
    if (editingId.value) await updateCustomer({ ...form.value, customerId: editingId.value })
    else await createCustomer(form.value)
    closeDialog()
    loadData()
  } catch (e) { console.error(e) }
}

async function handleDelete(id: number) {
  if (!confirm('确认删除该客户？')) return
  try { await deleteCustomer(id); loadData() }
  catch (e) { console.error(e) }
}

async function handleClaim(row: CustomerListRow) {
  if (!confirm(`确认领取公海客户「${row.customerName}」？领取后进入保护期。`)) return
  try { await claimCustomer(row.customerId); loadData() }
  catch (e) { console.error(e) }
}

async function handleRelease(row: CustomerListRow) {
  if (!confirm(`确认将「${row.customerName}」退回公海？`)) return
  try { await releaseCustomer(row.customerId); loadData() }
  catch (e) { console.error(e) }
}

async function handleReveal(row: CustomerListRow) {
  if (!row.primaryContactId) return
  const reason = prompt('查看明文联系方式需填写理由（将记入审计日志）：', '电话沟通客户订单')
  if (!reason?.trim()) return
  try {
    const contact: ContactRow = await revealContact(row.customerId, row.primaryContactId, reason.trim())
    alert(`${contact.name}：${contact.phone ?? '—'} / ${contact.email ?? '—'}\n本次查看已留痕。`)
  } catch (e) { console.error(e) }
}

// ── 跟进留痕（只有系统内登记的沟通才计入有效跟进）────────────────
const followOpen = ref(false)
const followCustomerId = ref<number | null>(null)
const followForm = ref({ channel: 'wechat', content: '', nextAction: '' })
function openFollowDialog(row: CustomerListRow) {
  followCustomerId.value = row.customerId
  followForm.value = { channel: 'wechat', content: '', nextAction: '' }
  followOpen.value = true
}
async function submitFollow() {
  if (!followCustomerId.value || !followForm.value.content.trim()) return
  try {
    await addFollowUp(followCustomerId.value, followForm.value)
    followOpen.value = false
    loadData()
  } catch (e) { console.error(e) }
}

// ── 新建前查重提示（独立按钮，避免自动弹窗打断快速录入）────────────
const dupOpen = ref(false)
const dupKeyword = ref('')
const dupRows = ref<DuplicateHint[]>([])
async function runDuplicate() {
  try { dupRows.value = await checkDuplicate({ name: dupKeyword.value.trim() }) }
  catch { dupRows.value = [] }
}
</script>

<template>
  <div>
    <PageHeader title="客户管理" :sub="`共 ${total} 个客户`">
      <template #actions>
        <button
          v-if="perms.hasPerm('crm:customer:manage')"
          class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
          @click="openCreateDialog"
        >
          <Plus :size="13" />
          新建客户
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="cf" :fields="CUSTOMER_FIELDS" :count-matches="countMatches" />

      <!-- Search bar -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] px-3 py-2.5 flex items-center gap-2 flex-wrap">
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground pointer-events-none" />
          <input
            v-model="keyword"
            placeholder="搜索客户名称..."
            class="h-[var(--row-h)] pl-7 pr-3 w-[200px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            @keyup.enter="search"
          />
        </div>
        <select
          v-model="levelFilter"
          class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none"
          @change="search"
        >
          <option value="">全部等级</option>
          <option value="A">A 级</option>
          <option value="B">B 级</option>
          <option value="C">C 级</option>
        </select>
        <select
          v-model="statusFilter"
          class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none"
          @change="search"
        >
          <option value="">全部状态</option>
          <option value="active">活跃</option>
          <option value="prospect">潜在</option>
          <option value="inactive">停用</option>
        </select>
        <select
          v-model="scopeFilter"
          class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-foreground bg-background"
          @change="search"
        >
          <option value="all">全部可见</option>
          <option value="mine">我的客户</option>
          <option value="pool">公海客户</option>
        </select>
        <select
          v-model="stageFilter"
          class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-foreground bg-background"
          @change="search"
        >
          <option value="">全部阶段</option>
          <option value="lead">线索</option>
          <option value="prospect">潜客</option>
          <option value="qualified">已确认意向</option>
          <option value="won">成交</option>
          <option value="pool">公海待领取</option>
        </select>
        <button
          class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent flex items-center gap-1"
          @click="dupOpen = true"
        ><ShieldAlert :size="12" />客户查重</button>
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
  </div>

  <!-- Dialog -->
  <Teleport to="body">
    <div v-if="dialogOpen" class="fixed inset-0 z-50 flex items-center justify-center" @click.self="closeDialog">
      <div class="absolute inset-0 bg-black/40" />
      <div class="relative z-10 w-[480px] bg-card border border-border rounded-[var(--radius-lg)] shadow-lg">
        <div class="flex items-center justify-between px-5 py-4 border-b border-border">
          <h3 class="text-[14px] font-semibold">{{ editingId ? '编辑客户' : '新建客户' }}</h3>
          <button class="p-1 rounded text-muted-foreground hover:text-foreground cursor-pointer border-0 bg-transparent" @click="closeDialog">✕</button>
        </div>
        <div class="px-5 py-4 space-y-4">
          <div>
            <label class="block text-[12px] font-medium mb-1.5">客户名称 <span class="text-danger">*</span></label>
            <input v-model="form.customerName" type="text" placeholder="请输入客户名称"
              class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div class="grid grid-cols-3 gap-3">
            <div>
              <label class="block text-[12px] font-medium mb-1.5">客户类型</label>
              <select v-model="form.customerType" class="w-full h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground">
                <option value="customer">客户</option>
                <option value="agent">代理商</option>
                <option value="franchisee">加盟商</option>
              </select>
            </div>
            <div>
              <label class="block text-[12px] font-medium mb-1.5">生命周期</label>
              <select v-model="form.lifecycleStage" class="w-full h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground">
                <option value="prospect">潜客</option>
                <option value="qualified">已确认意向</option>
                <option value="won">成交</option>
              </select>
            </div>
            <div>
              <label class="block text-[12px] font-medium mb-1.5">隐私级别</label>
              <select v-model="form.privacyLevel" class="w-full h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground">
                <option value="restricted">受限（留痕查看）</option>
                <option value="normal">普通</option>
              </select>
            </div>
          </div>
          <div>
            <label class="block text-[12px] font-medium mb-1.5">行业</label>
            <input v-model="form.industryType" type="text" placeholder="如：制造业、贸易"
              class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div class="grid grid-cols-2 gap-4">
            <div>
              <label class="block text-[12px] font-medium mb-1.5">客户等级</label>
              <select v-model="form.level" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
                <option value="A">A 级（重要）</option>
                <option value="B">B 级（普通）</option>
                <option value="C">C 级（待开发）</option>
              </select>
            </div>
            <div>
              <label class="block text-[12px] font-medium mb-1.5">状态</label>
              <select v-model="form.status" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
                <option value="prospect">潜在客户</option>
                <option value="active">活跃</option>
                <option value="inactive">停用</option>
              </select>
            </div>
          </div>
          <div>
            <label class="block text-[12px] font-medium mb-1.5">备注</label>
            <textarea v-model="form.remark" rows="2" placeholder="备注信息（可选）"
              class="w-full px-3 py-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary resize-none" />
          </div>
        </div>
        <div class="flex items-center justify-end gap-2 px-5 py-4 border-t border-border">
          <button class="h-8 px-4 text-[13px] border border-border rounded-[var(--radius)] text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="closeDialog">取消</button>
          <button v-if="perms.hasPerm('crm:customer:manage')" class="h-8 px-4 text-[13px] bg-primary text-primary-foreground rounded-[var(--radius)] hover:brightness-105 transition-all cursor-pointer border-0" @click="handleSubmit">{{ editingId ? '保存' : '创建' }}</button>
        </div>
      </div>
    </div>
  </Teleport>

  <!-- 查重：只显示“是否已有负责人”，不展示联系方式 -->
  <Teleport to="body">
    <div v-if="dupOpen" class="fixed inset-0 z-50 flex items-center justify-center" @click.self="dupOpen = false">
      <div class="absolute inset-0 bg-black/40" />
      <div class="relative z-10 w-[520px] bg-card border border-border rounded-[var(--radius-lg)] shadow-lg">
        <div class="flex items-center justify-between px-5 py-4 border-b border-border">
          <h3 class="text-[14px] font-semibold">客户查重（防止撞单）</h3>
          <button class="p-1 rounded text-muted-foreground hover:text-foreground cursor-pointer border-0 bg-transparent" @click="dupOpen = false">✕</button>
        </div>
        <div class="px-5 py-4 space-y-3">
          <div class="flex gap-2">
            <input v-model="dupKeyword" placeholder="客户名称或关键词"
              class="flex-1 h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground" />
            <button class="h-8 px-4 text-[13px] bg-primary text-primary-foreground rounded-[var(--radius)] border-0 cursor-pointer" @click="runDuplicate">查询</button>
          </div>
          <div v-if="dupRows.length" class="space-y-2">
            <div v-for="d in dupRows" :key="d.customerId" class="p-3 border border-border rounded-[var(--radius)] text-[12px]">
              <div class="font-medium">{{ d.customerName }} <span class="font-mono text-muted-foreground">{{ d.customerCode }}</span></div>
              <div class="text-muted-foreground mt-1 flex items-center gap-1"><Eye :size="12" />{{ d.message }}</div>
            </div>
          </div>
          <div v-else class="text-[12px] text-muted-foreground">输入关键词后点击查询；系统只返回归属提示，不返回联系方式。</div>
        </div>
      </div>
    </div>
  </Teleport>

  <!-- 跟进留痕 -->
  <Teleport to="body">
    <div v-if="followOpen" class="fixed inset-0 z-50 flex items-center justify-center" @click.self="followOpen = false">
      <div class="absolute inset-0 bg-black/40" />
      <div class="relative z-10 w-[460px] bg-card border border-border rounded-[var(--radius-lg)] shadow-lg">
        <div class="flex items-center justify-between px-5 py-4 border-b border-border">
          <h3 class="text-[14px] font-semibold">登记客户跟进</h3>
          <button class="p-1 rounded text-muted-foreground hover:text-foreground cursor-pointer border-0 bg-transparent" @click="followOpen = false">✕</button>
        </div>
        <div class="px-5 py-4 space-y-3">
          <select v-model="followForm.channel" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground">
            <option value="wechat">企微/微信</option>
            <option value="phone">电话</option>
            <option value="visit">拜访</option>
            <option value="email">邮件</option>
            <option value="other">其他</option>
          </select>
          <textarea v-model="followForm.content" rows="3" placeholder="沟通内容（必填，将计入有效跟进）"
            class="w-full px-3 py-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground resize-none" />
          <input v-model="followForm.nextAction" placeholder="下一步动作（可选）"
            class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground" />
          <div class="text-[11px] text-muted-foreground">所有跟进均写入系统日志；私下联系不会计入保护期有效跟进。</div>
        </div>
        <div class="flex justify-end gap-2 px-5 py-4 border-t border-border">
          <button class="h-8 px-4 text-[13px] border border-border rounded-[var(--radius)] bg-transparent text-foreground cursor-pointer" @click="followOpen = false">取消</button>
          <button class="h-8 px-4 text-[13px] bg-primary text-primary-foreground rounded-[var(--radius)] border-0 cursor-pointer" @click="submitFollow">保存跟进</button>
        </div>
      </div>
    </div>
  </Teleport>
</template>
