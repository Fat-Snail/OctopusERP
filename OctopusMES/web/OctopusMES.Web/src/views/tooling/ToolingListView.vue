<script setup lang="ts">
import { ref, computed, onMounted } from 'vue'
import { Plus, Search, X, Pencil, RefreshCw } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'
import { TOOLING_FIELDS } from '@/lib/mesFilterFields'
import { useMesPermsStore } from '@/store/modules/mesPerms'
import { getToolingList, createTooling, updateTooling } from '@/api/tooling'
import {
  toolingTypeLabel,
  toolingOwnershipLabel,
  toolingAmortizeLabel,
  toolingStatusLabel,
  type ToolingRow,
  type ToolingInput,
  type ToolingType,
  type ToolingOwnership,
  type ToolingAmortizeMode,
  type ToolingStatus,
} from '@/api/tooling/types'
import { getSupplierList } from '@/api/supplier'
import type { SupplierListRow } from '@/api/supplier/types'
import { fmtMoney, fmtQty, fmtTime, messageOf } from '@/utils/format'

const perms = useMesPermsStore()
const canManage = computed(() => perms.hasPerm('mes:tooling:manage'))

const rows = ref<ToolingRow[]>([])

const { filteredRows: filteredRows, ...filter } = useLocalCustomFilter({ rows: rows, fields: TOOLING_FIELDS, pageKey: 'mes-tooling', tabPath: '/tooling' })

const loading = ref(false)
const error = ref('')
const notice = ref('')

const keyword = ref('')
const statusFilter = ref<ToolingStatus | ''>('')

const statusOptions: ToolingStatus[] = ['pending', 'in_progress', 'trial', 'mass_production', 'retired']
const typeOptions: ToolingType[] = ['injection', 'hidden_variant', 'blister']
const ownershipOptions: ToolingOwnership[] = ['company', 'supplier', 'shared']
const amortizeOptions: ToolingAmortizeMode[] = ['unit_price', 'separate', 'one_time']

const suppliers = ref<SupplierListRow[]>([])

async function loadData() {
  loading.value = true
  error.value = ''
  try {
    rows.value = await getToolingList({
      keyword: keyword.value.trim() || undefined,
      status: statusFilter.value || undefined,
    })
  } catch (e) {
    error.value = messageOf(e)
    rows.value = []
  } finally {
    loading.value = false
  }
}

function search() { loadData() }
function reset() { keyword.value = ''; statusFilter.value = ''; loadData() }

onMounted(async () => {
  await perms.fetchPerms()
  await loadData()
  try {
    suppliers.value = (await getSupplierList({ pageNum: 1, pageSize: 100 })).rows
  } catch { suppliers.value = [] }
})

function statusClass(status: ToolingStatus): string {
  switch (status) {
    case 'pending': return 'bg-muted text-muted-foreground'
    case 'in_progress': return 'bg-[color-mix(in_oklch,var(--info)_14%,transparent)] text-[var(--info)]'
    case 'trial': return 'bg-[color-mix(in_oklch,var(--warning)_14%,transparent)] text-[var(--warning)]'
    case 'mass_production': return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
    default: return 'bg-muted text-muted-foreground'
  }
}

function typeClass(type: ToolingType): string {
  if (type === 'hidden_variant') return 'bg-[color-mix(in_oklch,var(--warning)_14%,transparent)] text-[var(--warning)]'
  return 'bg-muted text-muted-foreground'
}

// ── 新建 / 编辑 ────────────────────────────────────────────────────────────
const dialogOpen = ref(false)
const editingId = ref<number | null>(null)
const saving = ref(false)
const formError = ref('')

function emptyForm(): ToolingInput {
  return {
    name: '',
    toolingType: 'injection',
    materialCode: '',
    supplierId: null,
    ownership: 'company',
    amortizeMode: 'unit_price',
    cost: 0,
    amortizedQty: 0,
    lifeShots: null,
    usedShots: 0,
    status: 'pending',
    remark: '',
  }
}

const form = ref<ToolingInput>(emptyForm())

function openCreateDialog() {
  editingId.value = null
  formError.value = ''
  form.value = emptyForm()
  dialogOpen.value = true
}

function openEditDialog(row: ToolingRow) {
  editingId.value = row.toolingId
  formError.value = ''
  form.value = {
    name: row.name,
    toolingType: row.toolingType,
    materialCode: row.materialCode ?? '',
    supplierId: row.supplierId,
    ownership: row.ownership,
    amortizeMode: row.amortizeMode,
    cost: row.cost,
    amortizedQty: row.amortizedQty,
    lifeShots: row.lifeShots,
    usedShots: row.usedShots,
    status: row.status,
    remark: row.remark ?? '',
  }
  dialogOpen.value = true
}

async function handleSubmit() {
  formError.value = ''
  const f = form.value
  if (!f.name.trim()) { formError.value = '请填写模具名称'; return }
  const payload: ToolingInput = {
    name: f.name.trim(),
    toolingType: f.toolingType ?? 'injection',
    materialCode: f.materialCode?.trim() || null,
    supplierId: f.supplierId ?? null,
    ownership: f.ownership ?? 'company',
    amortizeMode: f.amortizeMode ?? 'unit_price',
    cost: Number(f.cost) || 0,
    amortizedQty: Number(f.amortizedQty) || 0,
    lifeShots: f.lifeShots == null || Number.isNaN(Number(f.lifeShots)) ? null : Number(f.lifeShots),
    usedShots: f.usedShots == null || Number.isNaN(Number(f.usedShots)) ? 0 : Number(f.usedShots),
    status: f.status ?? 'pending',
    remark: f.remark?.trim() || null,
  }
  saving.value = true
  try {
    if (editingId.value == null) {
      await createTooling(payload)
      notice.value = `已登记模具「${payload.name}」`
    } else {
      await updateTooling(editingId.value, payload)
      notice.value = `已更新模具「${payload.name}」`
    }
    dialogOpen.value = false
    await loadData()
  } catch (e) {
    formError.value = messageOf(e)
  } finally {
    saving.value = false
  }
}

function supplierLabel(id: number | null): string {
  if (id == null) return '—'
  return suppliers.value.find(s => s.supplierId === id)?.supplierName ?? `供应商#${id}`
}
</script>

<template>
  <div>
    <PageHeader title="模具台账" :sub="`模具 / 工装 ${filteredRows.length} 副 · 归属 · 寿命模次 · 摊销方式（摊入单价 / 单独报价 / 一次性）`">
      <template #actions>
        <button class="flex items-center gap-1.5 h-8 px-3 border border-input rounded-[var(--radius)] text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" :disabled="loading" @click="loadData">
          <RefreshCw :size="13" :class="loading ? 'animate-spin' : ''" />刷新
        </button>
        <button
          v-if="canManage"
          class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
          @click="openCreateDialog"
        >
          <Plus :size="13" />登记模具
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="filter" :fields="TOOLING_FIELDS" :count-matches="filter.countMatches" />
      <div v-if="notice" class="flex items-center justify-between gap-2 px-3 py-2 rounded-[var(--radius)] bg-[color-mix(in_oklch,var(--success)_12%,transparent)] text-[var(--success)] text-[12px]">
        <span>{{ notice }}</span>
        <button class="border-0 bg-transparent cursor-pointer text-current opacity-70 hover:opacity-100" @click="notice = ''"><X :size="12" /></button>
      </div>
      <div v-if="error" class="px-3 py-2 rounded-[var(--radius)] bg-[color-mix(in_oklch,var(--danger)_12%,transparent)] text-[var(--danger)] text-[12px]">{{ error }}</div>

      <!-- Search bar -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] px-3 py-2.5 flex items-center gap-2 flex-wrap">
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground pointer-events-none" />
          <input
            v-model="keyword"
            placeholder="搜索模具编码 / 名称 / 物料..."
            class="h-[var(--row-h)] pl-7 pr-3 w-[230px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            @keyup.enter="search"
          />
        </div>
        <select v-model="statusFilter" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="search">
          <option value="">全部状态</option>
          <option v-for="s in statusOptions" :key="s" :value="s">{{ toolingStatusLabel[s] }}</option>
        </select>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" @click="search">搜索</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-muted-foreground hover:text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent flex items-center gap-1" @click="reset">
          <X :size="11" />重置
        </button>
      </div>

      <!-- Table -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="flex items-center justify-center py-16 text-[13px] text-muted-foreground">加载中...</div>
        <div v-else class="overflow-x-auto">
          <table class="w-full border-collapse">
            <thead>
              <tr class="bg-[var(--subtle)] border-b border-border">
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">模具编码 / 名称</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">类型</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">对应物料</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">开模厂家</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">归属</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">摊销方式</th>
                <th class="text-right text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">模具费</th>
                <th class="text-right text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">摊销数量</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">寿命（已用 / 总）</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">状态</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">操作</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="row in filteredRows" :key="row.toolingId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)] transition-colors">
                <td class="px-3 py-2.5">
                  <div class="text-[12px] font-medium text-foreground">{{ row.name }}</div>
                  <div class="text-[11px] font-mono-tnum text-muted-foreground">{{ row.toolingCode }} · {{ fmtTime(row.updatedAt) }}</div>
                </td>
                <td class="px-3 py-2.5">
                  <span :class="['inline-flex items-center px-2 py-0.5 rounded-full text-[10.5px] font-medium whitespace-nowrap', typeClass(row.toolingType)]">
                    {{ toolingTypeLabel[row.toolingType] || row.toolingType }}
                  </span>
                </td>
                <td class="px-3 py-2.5 text-[11.5px] font-mono-tnum text-muted-foreground">{{ row.materialCode || '—' }}</td>
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ row.supplierName || supplierLabel(row.supplierId) }}</td>
                <td class="px-3 py-2.5 text-[12px] text-foreground">{{ toolingOwnershipLabel[row.ownership] || row.ownership }}</td>
                <td class="px-3 py-2.5 text-[12px] text-foreground">{{ toolingAmortizeLabel[row.amortizeMode] || row.amortizeMode }}</td>
                <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum text-foreground whitespace-nowrap">{{ fmtMoney(row.cost) }}</td>
                <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum text-muted-foreground whitespace-nowrap">{{ row.amortizedQty > 0 ? `${fmtQty(row.amortizedQty)} 套` : '—' }}</td>
                <td class="px-3 py-2.5">
                  <template v-if="row.lifeShots != null">
                    <div class="text-[11.5px] font-mono-tnum text-foreground">{{ fmtQty(row.usedShots) }} / {{ fmtQty(row.lifeShots) }}</div>
                    <div class="mt-1 w-[96px] h-1.5 rounded-full bg-muted overflow-hidden">
                      <div class="h-full rounded-full bg-primary" :style="{ width: `${Math.max(0, Math.min(100, row.lifeRemainingPct ?? 0))}%` }" />
                    </div>
                    <div class="text-[10.5px] text-muted-foreground mt-0.5">剩余寿命 {{ row.lifeRemainingPct ?? '—' }}%</div>
                  </template>
                  <span v-else class="text-[11px] text-muted-foreground">—</span>
                </td>
                <td class="px-3 py-2.5">
                  <span :class="['inline-flex items-center px-2 py-0.5 rounded-full text-[10.5px] font-medium whitespace-nowrap', statusClass(row.status)]">
                    {{ toolingStatusLabel[row.status] || row.status }}
                  </span>
                </td>
                <td class="px-3 py-2.5">
                  <button
                    v-if="canManage"
                    class="p-1 rounded text-muted-foreground hover:text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer border-0 bg-transparent"
                    title="编辑"
                    @click="openEditDialog(row)"
                  >
                    <Pencil :size="13" />
                  </button>
                  <span v-else class="text-[11px] text-muted-foreground">—</span>
                </td>
              </tr>
              <tr v-if="filteredRows.length === 0">
                <td colspan="11" class="text-center py-12 text-[13px] text-muted-foreground">暂无模具台账</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </div>

    <!-- Dialog -->
    <Teleport to="body">
      <div v-if="dialogOpen" class="fixed inset-0 z-50 flex items-center justify-center" @click.self="dialogOpen = false">
        <div class="absolute inset-0 bg-black/40" />
        <div class="relative z-10 w-[680px] max-h-[86vh] overflow-y-auto bg-card border border-border rounded-[var(--radius-lg)] shadow-lg">
          <div class="flex items-center justify-between px-5 py-4 border-b border-border">
            <h3 class="text-[14px] font-semibold text-foreground">{{ editingId ? '编辑模具' : '登记模具' }}</h3>
            <button class="p-1 rounded text-muted-foreground hover:text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer border-0 bg-transparent" @click="dialogOpen = false"><X :size="14" /></button>
          </div>
          <div class="px-5 py-4 space-y-4">
            <div v-if="formError" class="px-3 py-2 rounded-[var(--radius)] bg-[color-mix(in_oklch,var(--danger)_12%,transparent)] text-[var(--danger)] text-[12px]">{{ formError }}</div>

            <div>
              <label class="block text-[12px] font-medium text-foreground mb-1.5">模具名称 <span class="text-danger">*</span></label>
              <input v-model="form.name" type="text" placeholder="如：生肖系列·公仔注塑模（6 穴）" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
            </div>

            <div class="grid grid-cols-3 gap-4">
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">模具类型</label>
                <select v-model="form.toolingType" class="w-full h-8 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
                  <option v-for="t in typeOptions" :key="t" :value="t">{{ toolingTypeLabel[t] }}</option>
                </select>
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">对应物料编码</label>
                <input v-model="form.materialCode" type="text" placeholder="如：MAT-EY-009" class="w-full h-8 px-3 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">开模厂家</label>
                <select v-model="form.supplierId" class="w-full h-8 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
                  <option :value="null">未指定</option>
                  <option v-for="s in suppliers" :key="s.supplierId" :value="s.supplierId">{{ s.supplierName }}</option>
                </select>
              </div>
            </div>

            <div class="grid grid-cols-3 gap-4">
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">模具归属</label>
                <select v-model="form.ownership" class="w-full h-8 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
                  <option v-for="o in ownershipOptions" :key="o" :value="o">{{ toolingOwnershipLabel[o] }}</option>
                </select>
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">摊销方式</label>
                <select v-model="form.amortizeMode" class="w-full h-8 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
                  <option v-for="m in amortizeOptions" :key="m" :value="m">{{ toolingAmortizeLabel[m] }}</option>
                </select>
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">状态</label>
                <select v-model="form.status" class="w-full h-8 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
                  <option v-for="s in statusOptions" :key="s" :value="s">{{ toolingStatusLabel[s] }}</option>
                </select>
              </div>
            </div>

            <div class="grid grid-cols-4 gap-4">
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">模具费（元）</label>
                <input v-model.number="form.cost" type="number" min="0" step="0.01" class="w-full h-8 px-3 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">摊销数量（套）</label>
                <input v-model.number="form.amortizedQty" type="number" min="0" class="w-full h-8 px-3 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">寿命模次</label>
                <input v-model.number="form.lifeShots" type="number" min="0" placeholder="如 30000" class="w-full h-8 px-3 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">已用模次</label>
                <input v-model.number="form.usedShots" type="number" min="0" class="w-full h-8 px-3 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
            </div>

            <div>
              <label class="block text-[12px] font-medium text-foreground mb-1.5">备注（摊销口径、寿命说明等）</label>
              <textarea v-model="form.remark" filteredRows="2" class="w-full px-3 py-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
            </div>
          </div>
          <div class="flex items-center justify-end gap-2 px-5 py-4 border-t border-border">
            <button class="h-8 px-4 text-[13px] border border-border rounded-[var(--radius)] text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="dialogOpen = false">取消</button>
            <button class="h-8 px-4 text-[13px] bg-primary text-primary-foreground rounded-[var(--radius)] hover:brightness-105 transition-all cursor-pointer border-0 disabled:opacity-50" :disabled="saving" @click="handleSubmit">{{ saving ? '保存中...' : '保存' }}</button>
          </div>
        </div>
      </div>
    </Teleport>
  </div>
</template>
