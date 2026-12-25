<script setup lang="ts">
import { ref, computed, onMounted } from 'vue'
import { useRouter } from 'vue-router'
import { Plus, Search, X, Eye, Trash2, FileText } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'
import { RFQ_FIELDS } from '@/lib/mesFilterFields'
import { useMesPermsStore } from '@/store/modules/mesPerms'
import { getRfqList, createRfq } from '@/api/rfq'
import {
  rfqStatusLabel,
  type RfqListRow,
  type RfqStatus,
  type RfqItemInput,
  type RfqCreateInput,
} from '@/api/rfq/types'
import { fmtDate, fmtQty, fmtTime, messageOf } from '@/utils/format'

const router = useRouter()
const perms = useMesPermsStore()
const canManage = computed(() => perms.hasPerm('mes:rfq:manage'))

const rows = ref<RfqListRow[]>([])

const { filteredRows: filteredRows, ...filter } = useLocalCustomFilter({ rows: rows, fields: RFQ_FIELDS, pageKey: 'mes-rfq', tabPath: '/rfq' })

const loading = ref(false)
const error = ref('')
const notice = ref('')

const keyword = ref('')
const statusFilter = ref<RfqStatus | ''>('')

const statusOptions: RfqStatus[] = ['draft', 'sent', 'quoted', 'awarded', 'converted', 'cancelled']

function statusClass(status: RfqStatus): string {
  switch (status) {
    case 'draft': return 'bg-muted text-muted-foreground'
    case 'sent': return 'bg-[color-mix(in_oklch,var(--warning)_14%,transparent)] text-[var(--warning)]'
    case 'quoted': return 'bg-[color-mix(in_oklch,var(--info)_14%,transparent)] text-[var(--info)]'
    case 'awarded': return 'bg-primary-soft text-[var(--primary-soft-fg)]'
    case 'converted': return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
    default: return 'bg-muted text-muted-foreground'
  }
}

async function loadData() {
  loading.value = true
  error.value = ''
  try {
    rows.value = await getRfqList({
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
})

// ── 新建询价 ───────────────────────────────────────────────────────────────
const dialogOpen = ref(false)
const saving = ref(false)
const formError = ref('')

function emptyItem(): RfqItemInput {
  return { materialCode: '', materialName: '', unit: '只', quantity: 5000, specJson: '{}', remark: '' }
}

const form = ref<RfqCreateInput>({
  title: '',
  requiredDate: '',
  estFirstBatchQty: 5000,
  estAnnualQty: 30000,
  remark: '',
  items: [emptyItem()],
})

function openCreateDialog() {
  formError.value = ''
  form.value = {
    title: '',
    requiredDate: '',
    estFirstBatchQty: 5000,
    estAnnualQty: 30000,
    remark: '',
    items: [emptyItem()],
  }
  dialogOpen.value = true
}

function addItemRow() {
  form.value.items.push(emptyItem())
}

function removeItemRow(idx: number) {
  if (form.value.items.length <= 1) return
  form.value.items.splice(idx, 1)
}

async function handleCreate() {
  formError.value = ''
  if (!form.value.title.trim()) { formError.value = '请填写询价标题'; return }
  const items = form.value.items
    .filter(i => i.materialCode.trim() && i.materialName.trim())
    .map(i => ({
      materialCode: i.materialCode.trim(),
      materialName: i.materialName.trim(),
      unit: i.unit?.trim() || null,
      quantity: Number(i.quantity) || 1,
      specJson: i.specJson?.trim() || '{}',
      remark: i.remark?.trim() || null,
    }))
  if (items.length === 0) { formError.value = '至少填写一行询价行（物料编码 + 名称）'; return }

  saving.value = true
  try {
    const created = await createRfq({
      title: form.value.title.trim(),
      requiredDate: form.value.requiredDate || null,
      estFirstBatchQty: Number(form.value.estFirstBatchQty) || 1,
      estAnnualQty: Number(form.value.estAnnualQty) || 1,
      remark: form.value.remark?.trim() || null,
      items,
    })
    dialogOpen.value = false
    notice.value = `已创建询价单 ${created.rfqCode}`
    await loadData()
    router.push(`/rfq/${created.rfqId}`)
  } catch (e) {
    formError.value = messageOf(e)
  } finally {
    saving.value = false
  }
}

function openDetail(row: RfqListRow) {
  router.push(`/rfq/${row.rfqId}`)
}
</script>

<template>
  <div>
    <PageHeader title="询价管理" :sub="`询价单（RFQ）共 ${filteredRows.length} 张 · 拆项报价 · 阶梯价 · 比价定标`">
      <template #actions>
        <button
          v-if="canManage"
          class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
          @click="openCreateDialog"
        >
          <Plus :size="13" />新建询价
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="filter" :fields="RFQ_FIELDS" :count-matches="filter.countMatches" />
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
            placeholder="搜索询价单号 / 标题..."
            class="h-[var(--row-h)] pl-7 pr-3 w-[220px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            @keyup.enter="search"
          />
        </div>
        <select
          v-model="statusFilter"
          class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none"
          @change="search"
        >
          <option value="">全部状态</option>
          <option v-for="s in statusOptions" :key="s" :value="s">{{ rfqStatusLabel[s] }}</option>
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
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">单号 / 标题</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">状态</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">采购员</th>
                <th class="text-right text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">首单 / 年度量</th>
                <th class="text-center text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">询价行</th>
                <th class="text-center text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">报价进度</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">中标供应商</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">需求到货</th>
                <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium">操作</th>
              </tr>
            </thead>
            <tbody>
              <tr
                v-for="row in filteredRows"
                :key="row.rfqId"
                class="border-b border-border last:border-0 hover:bg-[var(--subtle)] transition-colors cursor-pointer"
                @click="openDetail(row)"
              >
                <td class="px-3 py-2.5">
                  <div class="flex items-center gap-2">
                    <FileText :size="14" class="text-muted-foreground shrink-0" />
                    <div class="min-w-0">
                      <div class="text-[12px] font-medium text-foreground truncate max-w-[280px]">{{ row.title }}</div>
                      <div class="text-[11px] font-mono-tnum text-muted-foreground">{{ row.rfqCode }} · {{ fmtTime(row.createdAt) }}</div>
                    </div>
                  </div>
                </td>
                <td class="px-3 py-2.5">
                  <span :class="['inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium', statusClass(row.status)]">
                    {{ rfqStatusLabel[row.status] }}
                  </span>
                </td>
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ row.buyerName || `用户#${row.buyerId}` }}</td>
                <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum text-foreground">
                  {{ fmtQty(row.estFirstBatchQty) }} / {{ fmtQty(row.estAnnualQty) }}
                </td>
                <td class="px-3 py-2.5 text-center text-[12px] font-mono-tnum text-foreground">{{ row.itemCount }}</td>
                <td class="px-3 py-2.5 text-center text-[12px] font-mono-tnum">
                  <span :class="row.submittedQuoteCount > 0 ? 'text-[var(--success)] font-medium' : 'text-muted-foreground'">
                    {{ row.submittedQuoteCount }}
                  </span>
                  <span class="text-muted-foreground"> / {{ row.quoteCount }}</span>
                </td>
                <td class="px-3 py-2.5 text-[12px] text-foreground">{{ row.awardSupplierName || '—' }}</td>
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground font-mono-tnum">{{ fmtDate(row.requiredDate) }}</td>
                <td class="px-3 py-2.5">
                  <button
                    class="inline-flex items-center gap-1 h-7 px-2.5 rounded-[var(--radius)] border border-input text-[11px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent"
                    @click.stop="openDetail(row)"
                  >
                    <Eye :size="12" />查看 / 比价
                  </button>
                </td>
              </tr>
              <tr v-if="filteredRows.length === 0">
                <td colspan="9" class="text-center py-12 text-[13px] text-muted-foreground">暂无询价单</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </div>

    <!-- Create dialog -->
    <Teleport to="body">
      <div v-if="dialogOpen" class="fixed inset-0 z-50 flex items-center justify-center" @click.self="dialogOpen = false">
        <div class="absolute inset-0 bg-black/40" />
        <div class="relative z-10 w-[720px] max-h-[86vh] overflow-y-auto bg-card border border-border rounded-[var(--radius-lg)] shadow-lg">
          <div class="flex items-center justify-between px-5 py-4 border-b border-border">
            <h3 class="text-[14px] font-semibold text-foreground">新建询价单（RFQ）</h3>
            <button class="p-1 rounded text-muted-foreground hover:text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer border-0 bg-transparent" @click="dialogOpen = false"><X :size="14" /></button>
          </div>
          <div class="px-5 py-4 space-y-4">
            <div v-if="formError" class="px-3 py-2 rounded-[var(--radius)] bg-[color-mix(in_oklch,var(--danger)_12%,transparent)] text-[var(--danger)] text-[12px]">{{ formError }}</div>

            <div>
              <label class="block text-[12px] font-medium text-foreground mb-1.5">询价标题 <span class="text-danger">*</span></label>
              <input v-model="form.title" type="text" placeholder="如：生肖系列盲盒备货询价" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
            </div>

            <div class="grid grid-cols-3 gap-4">
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">首单预估量</label>
                <input v-model.number="form.estFirstBatchQty" type="number" min="1" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">年度返单预估</label>
                <input v-model.number="form.estAnnualQty" type="number" min="1" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1.5">需求到货日</label>
                <input v-model="form.requiredDate" type="date" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
            </div>

            <div>
              <label class="block text-[12px] font-medium text-foreground mb-1.5">询价说明</label>
              <textarea v-model="form.remark" filteredRows="2" placeholder="拆项口径、量档条件、模具归属等说明" class="w-full px-3 py-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
            </div>

            <div>
              <div class="flex items-center justify-between mb-1.5">
                <label class="text-[12px] font-medium text-foreground">询价行（供应商可报价的颗粒度）<span class="text-danger">*</span></label>
                <button class="inline-flex items-center gap-1 text-[11px] text-primary hover:underline cursor-pointer border-0 bg-transparent" @click="addItemRow">
                  <Plus :size="11" />增加询价行
                </button>
              </div>
              <div class="space-y-2">
                <div v-for="(item, idx) in form.items" :key="idx" class="border border-border rounded-[var(--radius)] p-2.5 space-y-2">
                  <div class="grid grid-cols-[110px_1fr_70px_90px_28px] gap-2 items-center">
                    <input v-model="item.materialCode" placeholder="物料编码" class="h-7 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
                    <input v-model="item.materialName" placeholder="物料名称（如：生肖盲盒·公仔白模）" class="h-7 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
                    <input v-model="item.unit" placeholder="单位" class="h-7 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
                    <input v-model.number="item.quantity" type="number" min="1" placeholder="数量" class="h-7 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
                    <button class="p-1 rounded text-muted-foreground hover:text-danger cursor-pointer border-0 bg-transparent disabled:opacity-30" :disabled="form.items.length <= 1" @click="removeItemRow(idx)">
                      <Trash2 :size="13" />
                    </button>
                  </div>
                  <input v-model="item.specJson" placeholder='规格快照 JSON（可选）：{"材质":"PVC/ABS","尺寸":"6cm","上色要求":"喷漆/移印"}' class="w-full h-7 px-2 text-[11px] font-mono-tnum border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
                </div>
              </div>
            </div>
          </div>
          <div class="flex items-center justify-end gap-2 px-5 py-4 border-t border-border">
            <button class="h-8 px-4 text-[13px] border border-border rounded-[var(--radius)] text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="dialogOpen = false">取消</button>
            <button class="h-8 px-4 text-[13px] bg-primary text-primary-foreground rounded-[var(--radius)] hover:brightness-105 transition-all cursor-pointer border-0 disabled:opacity-50" :disabled="saving" @click="handleCreate">
              {{ saving ? '创建中...' : '创建并进入比价' }}
            </button>
          </div>
        </div>
      </div>
    </Teleport>
  </div>
</template>
