<script setup lang="ts">
import { ref, computed, onMounted } from 'vue'
import { Plus, Search, X, Pencil, RefreshCw, AlertTriangle } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'
import { IQC_FIELDS } from '@/lib/mesFilterFields'
import { useMesPermsStore } from '@/store/modules/mesPerms'
import { getIqcList, createIqc, updateIqc } from '@/api/iqc'
import {
  defectTypeLabel,
  dispositionLabel,
  type IqcRow,
  type IqcInput,
  type IqcDefectType,
  type IqcDisposition,
} from '@/api/iqc/types'
import { getPurchaseList } from '@/api/purchase'
import type { PurchaseListRow } from '@/api/purchase/types'
import { fmtDate, fmtQty, fmtTime, messageOf } from '@/utils/format'

type RawPurchase = PurchaseListRow & {
  purchaseId?: number
  supplier?: { supplierName?: string } | null
}

const perms = useMesPermsStore()
const canManage = computed(() => perms.hasPerm('mes:iqc:manage'))

const rows = ref<IqcRow[]>([])

const { filteredRows: filteredRows, ...filter } = useLocalCustomFilter({ rows: rows, fields: IQC_FIELDS, pageKey: 'mes-iqc', tabPath: '/iqc' })

const loading = ref(false)
const error = ref('')
const notice = ref('')

const keyword = ref('')
const dispositionFilter = ref<IqcDisposition | ''>('')
const onlyException = ref(false)

const dispositions: IqcDisposition[] = ['accept', 'rework', 'return', 'replace', 'concession']
const defectTypes: IqcDefectType[] = ['scratch', 'color', 'hot_stamp_offset', 'damage', 'other']

const purchases = ref<RawPurchase[]>([])

async function loadData() {
  loading.value = true
  error.value = ''
  try {
    const list = await getIqcList({
      keyword: keyword.value.trim() || undefined,
      disposition: dispositionFilter.value || undefined,
    })
    rows.value = onlyException.value ? list.filter(r => r.hasException) : list
  } catch (e) {
    error.value = messageOf(e)
    rows.value = []
  } finally {
    loading.value = false
  }
}

function search() { loadData() }
function reset() {
  keyword.value = ''
  dispositionFilter.value = ''
  onlyException.value = false
  loadData()
}

onMounted(async () => {
  await perms.fetchPerms()
  await loadData()
  try {
    const res = await getPurchaseList({ pageNum: 1, pageSize: 100 })
    purchases.value = res.rows as unknown as RawPurchase[]
  } catch { purchases.value = [] }
})

function purchaseIdOf(p: RawPurchase): number {
  return p.purchaseId ?? p.purchaseOrderId ?? 0
}
function purchaseSupplierId(p: RawPurchase): number | null {
  return p.supplierId ?? null
}
function purchaseSupplierName(p: RawPurchase): string {
  return p.supplier?.supplierName ?? p.supplierName ?? `供应商#${p.supplierId}`
}

function dispositionClass(d: IqcDisposition): string {
  switch (d) {
    case 'accept': return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
    case 'concession': return 'bg-[color-mix(in_oklch,var(--info)_14%,transparent)] text-[var(--info)]'
    case 'replace': return 'bg-[color-mix(in_oklch,var(--warning)_14%,transparent)] text-[var(--warning)]'
    default: return 'bg-[color-mix(in_oklch,var(--danger)_14%,transparent)] text-[var(--danger)]'
  }
}

// ── 新增 / 编辑检验 ────────────────────────────────────────────────────────
const dialogOpen = ref(false)
const editingId = ref<number | null>(null)
const saving = ref(false)
const formError = ref('')

interface IqcForm {
  purchaseId: number | null
  supplierId: number | null
  inspectedQty: number
  defectQty: number
  defectType: IqcDefectType
  disposition: IqcDisposition
  replacementDueDate: string
  photoUrl: string
  remark: string
  inspectedAt: string
}

function emptyForm(): IqcForm {
  return {
    purchaseId: null,
    supplierId: null,
    inspectedQty: 50,
    defectQty: 0,
    defectType: 'other',
    disposition: 'accept',
    replacementDueDate: '',
    photoUrl: '',
    remark: '',
    inspectedAt: new Date().toISOString().slice(0, 10),
  }
}

const form = ref<IqcForm>(emptyForm())
const qualifiedQty = computed(() => Math.max(0, Number(form.value.inspectedQty || 0) - Number(form.value.defectQty || 0)))

function openCreateDialog() {
  editingId.value = null
  formError.value = ''
  const f = emptyForm()
  if (purchases.value.length > 0) {
    const first = purchases.value[0]
    f.purchaseId = purchaseIdOf(first)
    f.supplierId = purchaseSupplierId(first)
  }
  form.value = f
  dialogOpen.value = true
}

function openEditDialog(row: IqcRow) {
  editingId.value = row.inspectionId
  formError.value = ''
  form.value = {
    purchaseId: row.purchaseId,
    supplierId: row.supplierId,
    inspectedQty: row.inspectedQty,
    defectQty: row.defectQty,
    defectType: row.defectType,
    disposition: row.disposition,
    replacementDueDate: row.replacementDueDate ? row.replacementDueDate.slice(0, 10) : '',
    photoUrl: row.photoUrl ?? '',
    remark: row.remark ?? '',
    inspectedAt: row.inspectedAt ? row.inspectedAt.slice(0, 10) : '',
  }
  dialogOpen.value = true
}

function onPurchaseChange() {
  const p = purchases.value.find(x => purchaseIdOf(x) === form.value.purchaseId)
  if (p) form.value.supplierId = purchaseSupplierId(p)
}

async function handleSubmit() {
  formError.value = ''
  const f = form.value
  if (f.purchaseId == null || f.purchaseId <= 0) { formError.value = '请选择采购单'; return }
  const inspected = Number(f.inspectedQty) || 0
  const defect = Number(f.defectQty) || 0
  if (inspected < 0 || defect < 0) { formError.value = '检验数量不能为负'; return }
  if (defect > inspected) { formError.value = '不良数不能大于抽检数'; return }

  const payload: IqcInput = {
    purchaseId: f.purchaseId,
    supplierId: f.supplierId,
    inspectedQty: inspected,
    qualifiedQty: qualifiedQty.value,
    defectQty: defect,
    defectType: f.defectType,
    disposition: f.disposition,
    replacementDueDate: f.replacementDueDate || null,
    photoUrl: f.photoUrl.trim() || null,
    remark: f.remark.trim() || null,
    inspectedAt: f.inspectedAt ? `${f.inspectedAt}T00:00:00Z` : null,
  }

  saving.value = true
  try {
    if (editingId.value == null) {
      await createIqc(payload)
      notice.value = '来料检验已登记'
    } else {
      await updateIqc(editingId.value, payload)
      notice.value = '来料检验已更新'
    }
    dialogOpen.value = false
    await loadData()
  } catch (e) {
    formError.value = messageOf(e)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <div>
    <PageHeader title="来料检验（IQC）" :sub="`检验记录 ${filteredRows.length} 条 · 抽检 / 不良类型（刮花·色差·烫金偏移）/ 处置（接收·返工·退货·补货·让步）`">
      <template #actions>
        <button class="flex items-center gap-1.5 h-8 px-3 border border-input rounded-[var(--radius)] text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" :disabled="loading" @click="loadData">
          <RefreshCw :size="13" :class="loading ? 'animate-spin' : ''" />刷新
        </button>
        <button
          v-if="canManage"
          class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
          @click="openCreateDialog"
        >
          <Plus :size="13" />登记检验
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="filter" :fields="IQC_FIELDS" :count-matches="filter.countMatches" />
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
            placeholder="搜索检验单号 / 备注..."
            class="h-[var(--row-h)] pl-7 pr-3 w-[210px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            @keyup.enter="search"
          />
        </div>
        <select v-model="dispositionFilter" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="search">
          <option value="">全部处置</option>
          <option v-for="d in dispositions" :key="d" :value="d">{{ dispositionLabel[d] }}</option>
        </select>
        <label class="flex items-center gap-1.5 text-[12px] text-foreground cursor-pointer select-none">
          <input v-model="onlyException" type="checkbox" class="w-3.5 h-3.5 accent-primary" @change="search" />
          仅看异常（处置非接收）
        </label>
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
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">检验单 / 日期</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">采购单 / 供应商</th>
                <th class="text-right text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">抽检 / 合格 / 不良</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">不良类型</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">处置</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">补货交期</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">备注</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">操作</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="row in filteredRows" :key="row.inspectionId" :class="['border-b border-border last:border-0 transition-colors', row.hasException ? 'bg-[color-mix(in_oklch,var(--danger)_5%,transparent)] hover:bg-[color-mix(in_oklch,var(--danger)_8%,transparent)]' : 'hover:bg-[var(--subtle)]']">
                <td class="px-3 py-2.5">
                  <div class="text-[12px] font-mono-tnum text-foreground">{{ row.inspectionCode }}</div>
                  <div class="text-[11px] font-mono-tnum text-muted-foreground">{{ fmtDate(row.inspectedAt) }}</div>
                </td>
                <td class="px-3 py-2.5">
                  <div class="text-[12px] text-foreground">{{ row.purchaseCode || `PO#${row.purchaseId}` }}</div>
                  <div class="text-[11px] text-muted-foreground">{{ row.supplierName || '—' }}</div>
                </td>
                <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum whitespace-nowrap">
                  <span class="text-foreground">{{ fmtQty(row.inspectedQty) }}</span>
                  <span class="text-muted-foreground"> / </span>
                  <span class="text-foreground">{{ fmtQty(row.qualifiedQty) }}</span>
                  <span class="text-muted-foreground"> / </span>
                  <span :class="row.defectQty > 0 ? 'text-[var(--danger)] font-medium' : 'text-muted-foreground'">{{ fmtQty(row.defectQty) }}</span>
                </td>
                <td class="px-3 py-2.5 text-[12px] text-foreground">
                  <span v-if="row.defectQty > 0 || row.disposition !== 'accept'" class="inline-flex items-center gap-1">
                    <AlertTriangle v-if="row.defectQty > 0" :size="12" class="text-[var(--danger)]" />
                    {{ defectTypeLabel[row.defectType] || row.defectType }}
                  </span>
                  <span v-else class="text-muted-foreground">{{ defectTypeLabel[row.defectType] || row.defectType }}</span>
                </td>
                <td class="px-3 py-2.5">
                  <span :class="['inline-flex items-center px-2 py-0.5 rounded-full text-[10.5px] font-medium whitespace-nowrap', dispositionClass(row.disposition)]">
                    {{ dispositionLabel[row.disposition] || row.disposition }}
                  </span>
                </td>
                <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground whitespace-nowrap">{{ row.replacementDueDate ? fmtDate(row.replacementDueDate) : '—' }}</td>
                <td class="px-3 py-2.5 text-[11.5px] text-muted-foreground max-w-[260px]">{{ row.remark || '—' }}</td>
                <td class="px-3 py-2.5">
                  <button
                    v-if="canManage"
                    class="p-1 rounded text-muted-foreground hover:text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer border-0 bg-transparent"
                    title="编辑 / 更新处置"
                    @click="openEditDialog(row)"
                  >
                    <Pencil :size="13" />
                  </button>
                  <span v-else class="text-[11px] text-muted-foreground">—</span>
                </td>
              </tr>
              <tr v-if="filteredRows.length === 0">
                <td colspan="8" class="text-center py-12 text-[13px] text-muted-foreground">暂无检验记录</td>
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
        <div class="relative z-10 w-[660px] max-h-[88vh] overflow-y-auto bg-card border border-border rounded-[var(--radius-lg)] shadow-lg">
          <div class="flex items-center justify-between px-5 py-4 border-b border-border">
            <h3 class="text-[14px] font-semibold text-foreground">{{ editingId ? '编辑来料检验 / 更新处置' : '登记来料检验（IQC）' }}</h3>
            <button class="p-1 rounded text-muted-foreground hover:text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer border-0 bg-transparent" @click="dialogOpen = false"><X :size="14" /></button>
          </div>
          <div class="px-5 py-4 space-y-4">
            <div v-if="formError" class="px-3 py-2 rounded-[var(--radius)] bg-[color-mix(in_oklch,var(--danger)_12%,transparent)] text-[var(--danger)] text-[12px]">{{ formError }}</div>

            <div class="grid grid-cols-2 gap-4">
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">采购单 <span class="text-danger">*</span></label>
                <select v-model.number="form.purchaseId" class="w-full h-8 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" @change="onPurchaseChange">
                  <option :value="null">请选择采购单</option>
                  <option v-for="p in purchases" :key="purchaseIdOf(p)" :value="purchaseIdOf(p)">
                    {{ p.purchaseCode }} · {{ purchaseSupplierName(p) }}
                  </option>
                </select>
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">检验日期</label>
                <input v-model="form.inspectedAt" type="date" class="w-full h-8 px-3 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
            </div>

            <div class="grid grid-cols-3 gap-4">
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">抽检数</label>
                <input v-model.number="form.inspectedQty" type="number" min="0" class="w-full h-8 px-3 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">不良数</label>
                <input v-model.number="form.defectQty" type="number" min="0" class="w-full h-8 px-3 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">合格数（自动）</label>
                <div class="h-8 px-3 flex items-center text-[12px] font-mono-tnum text-foreground border border-border rounded-[var(--radius)] bg-[var(--subtle)]">{{ qualifiedQty }}</div>
              </div>
            </div>

            <div class="grid grid-cols-2 gap-4">
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">不良类型</label>
                <select v-model="form.defectType" class="w-full h-8 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
                  <option v-for="d in defectTypes" :key="d" :value="d">{{ defectTypeLabel[d] }}</option>
                </select>
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">处置方式</label>
                <select v-model="form.disposition" class="w-full h-8 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
                  <option v-for="d in dispositions" :key="d" :value="d">{{ dispositionLabel[d] }}</option>
                </select>
              </div>
            </div>

            <div class="grid grid-cols-2 gap-4">
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">补货交期（补货 / 返工 / 退货时填写）</label>
                <input v-model="form.replacementDueDate" type="date" class="w-full h-8 px-3 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">照片链接（拍照留痕，可选）</label>
                <input v-model="form.photoUrl" type="text" placeholder="/uploads/iqc/xxx.jpg" class="w-full h-8 px-3 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
            </div>

            <div>
              <label class="block text-[12px] font-medium text-foreground mb-1.5">备注（异常描述、已通知供应商、仓库暂扣说明等）</label>
              <textarea v-model="form.remark" filteredRows="3" class="w-full px-3 py-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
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
