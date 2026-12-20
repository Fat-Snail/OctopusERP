<script setup lang="ts">
import { ref, computed, onMounted } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ArrowLeft, Send, Plus, X, Trash2, RefreshCw, Award, ShoppingCart, CheckCircle2 } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { useMesPermsStore } from '@/store/modules/mesPerms'
import {
  getRfqDetail,
  getRfqCompare,
  sendRfq,
  submitRfqQuote,
  awardRfq,
  convertRfqToPo,
  cancelRfq,
} from '@/api/rfq'
import {
  rfqStatusLabel,
  quoteStatusLabel,
  costTypeLabel,
  COST_TYPES,
  type RfqDetailDto,
  type RfqCompareResult,
  type RfqQuoteDto,
  type RfqCostType,
  type RfqQuoteInput,
  type RfqQuoteTierInput,
} from '@/api/rfq/types'
import { getSupplierList } from '@/api/supplier'
import type { SupplierListRow } from '@/api/supplier/types'
import { categoryLabel } from '@/api/supplier/types'
import { fmtDate, fmtPrice, fmtQty, fmtTime, messageOf } from '@/utils/format'

const route = useRoute()
const router = useRouter()
const perms = useMesPermsStore()
const canManage = computed(() => perms.hasPerm('mes:rfq:manage'))

const rfqId = computed(() => Number(route.params.id))
const detail = ref<RfqDetailDto | null>(null)
const compare = ref<RfqCompareResult | null>(null)
const loading = ref(false)
const error = ref('')
const notice = ref('')
const busy = ref(false)

const suppliers = ref<SupplierListRow[]>([])

async function load() {
  if (!rfqId.value) return
  loading.value = true
  error.value = ''
  try {
    detail.value = await getRfqDetail(rfqId.value)
    compare.value = await getRfqCompare(rfqId.value)
  } catch (e) {
    error.value = messageOf(e)
    detail.value = null
    compare.value = null
  } finally {
    loading.value = false
  }
}

onMounted(async () => {
  await perms.fetchPerms()
  await load()
  try {
    const res = await getSupplierList({ pageNum: 1, pageSize: 100 })
    suppliers.value = res.rows
  } catch { suppliers.value = [] }
})

function rfqStatusClass(status: string): string {
  switch (status) {
    case 'draft': return 'bg-muted text-muted-foreground'
    case 'sent': return 'bg-[color-mix(in_oklch,var(--warning)_14%,transparent)] text-[var(--warning)]'
    case 'quoted': return 'bg-[color-mix(in_oklch,var(--info)_14%,transparent)] text-[var(--info)]'
    case 'awarded': return 'bg-primary-soft text-[var(--primary-soft-fg)]'
    case 'converted': return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
    default: return 'bg-muted text-muted-foreground'
  }
}

function specText(specJson: string): string {
  if (!specJson || specJson === '{}' || specJson === '[]') return '—'
  try {
    const obj = JSON.parse(specJson) as unknown
    if (obj && typeof obj === 'object' && !Array.isArray(obj)) {
      const parts = Object.entries(obj as Record<string, unknown>).map(([k, v]) =>
        `${k}：${typeof v === 'string' ? v : JSON.stringify(v)}`)
      if (parts.length) return parts.join('；')
    }
  } catch { /* 非 JSON：原样展示 */ }
  return specJson
}

function tierText(t: { minQty: number; maxQty: number | null; unitPrice: number }): string {
  return `${fmtQty(t.minQty)}~${t.maxQty == null ? '∞' : fmtQty(t.maxQty)}：${fmtPrice(t.unitPrice)}`
}

const canEditQuote = computed(() => {
  const s = detail.value?.status
  return s === 'sent' || s === 'quoted' || s === 'awarded'
})

// ── 发送询价 ──────────────────────────────────────────────────────────────
const sendOpen = ref(false)
const sendError = ref('')
const sendSelection = ref<number[]>([])

function openSendDialog() {
  sendError.value = ''
  sendSelection.value = detail.value?.quotes.map(q => q.supplierId) ?? []
  if (sendSelection.value.length === 0 && suppliers.value.length > 0) {
    const blindBox = suppliers.value.filter(s => s.category === 'semi_finished')
    sendSelection.value = (blindBox.length ? blindBox : suppliers.value).slice(0, 3).map(s => s.supplierId)
  }
  sendOpen.value = true
}

function toggleSendSupplier(id: number) {
  const idx = sendSelection.value.indexOf(id)
  if (idx >= 0) sendSelection.value.splice(idx, 1)
  else sendSelection.value.push(id)
}

async function handleSend() {
  if (!detail.value) return
  if (sendSelection.value.length === 0) { sendError.value = '请至少选择一家供应商'; return }
  busy.value = true
  sendError.value = ''
  try {
    await sendRfq(detail.value.rfqId, { supplierIds: sendSelection.value })
    sendOpen.value = false
    notice.value = `询价已发给 ${sendSelection.value.length} 家供应商，等待录入报价`
    await load()
  } catch (e) {
    sendError.value = messageOf(e)
  } finally {
    busy.value = false
  }
}

// ── 录入 / 更新供应商报价 ───────────────────────────────────────────────────
interface TierForm { minQty: number; maxQty: string; unitPrice: number }
interface LineForm {
  rfqItemId: number
  costType: RfqCostType
  itemName: string
  specText: string
  unitPrice: number
  quantity: number
  unit: string
  note: string
  tiers: TierForm[]
}
interface QuoteForm {
  supplierId: number | null
  taxIncluded: boolean
  freightIncluded: boolean
  quoteRemark: string
  deliveryDays: number | null
  validUntil: string
  lines: LineForm[]
}

const quoteOpen = ref(false)
const quoteError = ref('')
const quoteForm = ref<QuoteForm>(emptyQuoteForm())

function defaultTiers(price = 0): TierForm[] {
  return [
    { minQty: 0, maxQty: '500', unitPrice: price },
    { minQty: 501, maxQty: '2000', unitPrice: price },
    { minQty: 2001, maxQty: '5000', unitPrice: price },
    { minQty: 5001, maxQty: '', unitPrice: price },
  ]
}

function emptyQuoteForm(): QuoteForm {
  return {
    supplierId: null,
    taxIncluded: true,
    freightIncluded: true,
    quoteRemark: '',
    deliveryDays: null,
    validUntil: '',
    lines: [],
  }
}

function defaultLinesFromItems(): LineForm[] {
  const items = detail.value?.items ?? []
  return items.map(it => ({
    rfqItemId: it.rfqItemId,
    costType: 'material' as RfqCostType,
    itemName: it.materialName,
    specText: '',
    unitPrice: 0,
    quantity: 1,
    unit: '套',
    note: '',
    tiers: defaultTiers(0),
  }))
}

function quoteToForm(q: RfqQuoteDto): QuoteForm {
  return {
    supplierId: q.supplierId,
    taxIncluded: q.taxIncluded,
    freightIncluded: q.freightIncluded,
    quoteRemark: q.quoteRemark ?? '',
    deliveryDays: q.deliveryDays,
    validUntil: q.validUntil ? q.validUntil.slice(0, 10) : '',
    lines: q.lines.map(l => ({
      rfqItemId: l.rfqItemId,
      costType: l.costType,
      itemName: l.itemName,
      specText: l.specText ?? '',
      unitPrice: l.unitPrice,
      quantity: l.quantity,
      unit: l.unit ?? '套',
      note: l.note ?? '',
      tiers: l.tiers.map(t => ({
        minQty: t.minQty,
        maxQty: t.maxQty == null ? '' : String(t.maxQty),
        unitPrice: t.unitPrice,
      })),
    })),
  }
}

function applySupplierSelection(supplierId: number | null) {
  quoteForm.value.supplierId = supplierId
  if (supplierId == null) return
  const existing = detail.value?.quotes.find(q => q.supplierId === supplierId)
  if (existing && existing.lines.length > 0) {
    quoteForm.value = quoteToForm(existing)
  } else {
    quoteForm.value = {
      ...emptyQuoteForm(),
      supplierId,
      lines: defaultLinesFromItems(),
    }
  }
}

function openQuoteDialog(supplierId?: number) {
  quoteError.value = ''
  const target = supplierId ?? detail.value?.quotes.find(q => q.status === 'invited')?.supplierId ?? suppliers.value[0]?.supplierId ?? null
  applySupplierSelection(target)
  quoteOpen.value = true
}

function onQuoteSupplierChange() {
  const id = quoteForm.value.supplierId
  quoteError.value = ''
  if (id == null) return
  const existing = detail.value?.quotes.find(q => q.supplierId === id)
  if (existing && existing.lines.length > 0) {
    quoteForm.value = quoteToForm(existing)
  } else {
    const keepSupplierId = id
    quoteForm.value = { ...emptyQuoteForm(), supplierId: keepSupplierId, lines: defaultLinesFromItems() }
  }
}

function addQuoteLine() {
  const firstItem = detail.value?.items[0]
  if (!firstItem) return
  quoteForm.value.lines.push({
    rfqItemId: firstItem.rfqItemId,
    costType: 'material',
    itemName: firstItem.materialName,
    specText: '',
    unitPrice: 0,
    quantity: 1,
    unit: '套',
    note: '',
    tiers: defaultTiers(0),
  })
}

function removeQuoteLine(idx: number) {
  quoteForm.value.lines.splice(idx, 1)
}

function addTier(line: LineForm) {
  const last = line.tiers[line.tiers.length - 1]
  const nextMin = last ? Number(last.maxQty === '' ? last.minQty + 100 : last.maxQty) + 1 : 0
  line.tiers.push({ minQty: nextMin, maxQty: '', unitPrice: last?.unitPrice ?? 0 })
}

function removeTier(line: LineForm, idx: number) {
  line.tiers.splice(idx, 1)
}

async function handleSubmitQuote() {
  if (!detail.value) return
  quoteError.value = ''
  const f = quoteForm.value
  if (f.supplierId == null) { quoteError.value = '请选择供应商'; return }
  const lines = f.lines.filter(l => l.rfqItemId > 0 && l.itemName.trim())
  if (lines.length === 0) { quoteError.value = '至少填写一条分项报价行（含名称）'; return }

  const payloadLines: RfqQuoteInput['lines'] = lines.map(l => {
    const tiers: RfqQuoteTierInput[] = l.tiers
      .filter(t => t.maxQty.trim() === '' || Number(t.maxQty) >= Number(t.minQty))
      .map(t => ({
        minQty: Number(t.minQty) || 0,
        maxQty: t.maxQty.trim() === '' ? null : Number(t.maxQty),
        unitPrice: Number(t.unitPrice) || 0,
      }))
    return {
      rfqItemId: l.rfqItemId,
      costType: l.costType,
      itemName: l.itemName.trim(),
      specText: l.specText.trim() || null,
      unitPrice: Number(l.unitPrice) || 0,
      quantity: Number(l.quantity) || 1,
      unit: l.unit.trim() || null,
      note: l.note.trim() || null,
      tiers,
    }
  })

  busy.value = true
  try {
    await submitRfqQuote(detail.value.rfqId, {
      supplierId: f.supplierId,
      taxIncluded: f.taxIncluded,
      freightIncluded: f.freightIncluded,
      quoteRemark: f.quoteRemark.trim() || null,
      deliveryDays: f.deliveryDays == null || Number.isNaN(Number(f.deliveryDays)) ? null : Number(f.deliveryDays),
      validUntil: f.validUntil || null,
      lines: payloadLines,
    })
    quoteOpen.value = false
    notice.value = '供应商分项报价已保存，比价看板已更新'
    await load()
  } catch (e) {
    quoteError.value = messageOf(e)
  } finally {
    busy.value = false
  }
}

// ── 定标 / 转采购单 / 取消 ──────────────────────────────────────────────────
async function handleAward(q: { quoteId: number; supplierName: string }) {
  if (!detail.value) return
  if (!window.confirm(`确认定标给「${q.supplierName}」？其余报价将标记为未中标。`)) return
  busy.value = true
  error.value = ''
  try {
    await awardRfq(detail.value.rfqId, q.quoteId)
    notice.value = `已定标给 ${q.supplierName}`
    await load()
  } catch (e) {
    error.value = messageOf(e)
  } finally {
    busy.value = false
  }
}

async function handleConvert() {
  if (!detail.value) return
  if (!window.confirm('确认按首单量取阶梯价生成采购单？')) return
  busy.value = true
  error.value = ''
  try {
    const res = await convertRfqToPo(detail.value.rfqId)
    notice.value = `已生成采购单 ${res.purchaseCode}，金额 ${fmtPrice(res.totalAmount)}`
    await load()
  } catch (e) {
    error.value = messageOf(e)
  } finally {
    busy.value = false
  }
}

async function handleCancel() {
  if (!detail.value) return
  if (!window.confirm('确认取消该询价单？')) return
  busy.value = true
  error.value = ''
  try {
    await cancelRfq(detail.value.rfqId)
    notice.value = '询价单已取消'
    await load()
  } catch (e) {
    error.value = messageOf(e)
  } finally {
    busy.value = false
  }
}

function compareCell(rowIndex: number, supplierIndex: number) {
  const row = compare.value?.rows[rowIndex]
  const supplier = compare.value?.suppliers[supplierIndex]
  if (!row || !supplier) return null
  return row.cells.find(c => c.quoteId === supplier.quoteId) ?? null
}

function goBack() {
  router.push('/rfq')
}
</script>

<template>
  <div>
    <PageHeader
      :title="detail ? detail.title : '询价单'"
      :sub="detail ? `${detail.rfqCode} · ${rfqStatusLabel[detail.status]}` : ''"
    >
      <template #actions>
        <button class="flex items-center gap-1.5 h-8 px-3 border border-input rounded-[var(--radius)] text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" @click="goBack">
          <ArrowLeft :size="13" />返回列表
        </button>
        <button class="flex items-center gap-1.5 h-8 px-3 border border-input rounded-[var(--radius)] text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" :disabled="loading" @click="load">
          <RefreshCw :size="13" :class="loading ? 'animate-spin' : ''" />刷新
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-4">
      <div v-if="notice" class="flex items-center justify-between gap-2 px-3 py-2 rounded-[var(--radius)] bg-[color-mix(in_oklch,var(--success)_12%,transparent)] text-[var(--success)] text-[12px]">
        <span>{{ notice }}</span>
        <button class="border-0 bg-transparent cursor-pointer text-current opacity-70 hover:opacity-100" @click="notice = ''"><X :size="12" /></button>
      </div>
      <div v-if="error" class="px-3 py-2 rounded-[var(--radius)] bg-[color-mix(in_oklch,var(--danger)_12%,transparent)] text-[var(--danger)] text-[12px]">{{ error }}</div>

      <div v-if="loading && !detail" class="bg-card border border-border rounded-[var(--radius-lg)] py-16 text-center text-[13px] text-muted-foreground">加载中...</div>

      <template v-else-if="detail">
        <!-- 头部概要卡 -->
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <div class="flex flex-wrap items-start gap-x-8 gap-y-3">
            <div>
              <div class="text-[11px] text-muted-foreground mb-1">状态</div>
              <span :class="['inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium', rfqStatusClass(detail.status)]">
                {{ rfqStatusLabel[detail.status] }}
              </span>
            </div>
            <div>
              <div class="text-[11px] text-muted-foreground mb-1">采购员</div>
              <div class="text-[13px] font-medium text-foreground">{{ detail.buyerName || `用户#${detail.buyerId}` }}</div>
            </div>
            <div>
              <div class="text-[11px] text-muted-foreground mb-1">首单量 / 年度返单</div>
              <div class="text-[13px] font-mono-tnum text-foreground">{{ fmtQty(detail.estFirstBatchQty) }} / {{ fmtQty(detail.estAnnualQty) }}</div>
            </div>
            <div>
              <div class="text-[11px] text-muted-foreground mb-1">需求到货日</div>
              <div class="text-[13px] font-mono-tnum text-foreground">{{ fmtDate(detail.requiredDate) }}</div>
            </div>
            <div>
              <div class="text-[11px] text-muted-foreground mb-1">中标供应商</div>
              <div class="text-[13px] font-medium text-foreground">{{ detail.awardSupplierName || '—' }}</div>
            </div>
            <div class="ml-auto flex items-center gap-2 flex-wrap">
              <button
                v-if="canManage && detail.status === 'draft'"
                class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0 disabled:opacity-50"
                :disabled="busy" @click="openSendDialog"
              >
                <Send :size="13" />发出询价
              </button>
              <button
                v-if="canManage && canEditQuote"
                class="flex items-center gap-1.5 h-8 px-3 border border-primary text-primary rounded-[var(--radius)] text-[12px] font-medium hover:bg-primary-soft transition-colors cursor-pointer bg-transparent disabled:opacity-50"
                :disabled="busy" @click="openQuoteDialog()"
              >
                <Plus :size="13" />录入报价
              </button>
              <button
                v-if="canManage && detail.status === 'awarded'"
                class="flex items-center gap-1.5 h-8 px-3 bg-[var(--success)] text-white rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0 disabled:opacity-50"
                :disabled="busy" @click="handleConvert"
              >
                <ShoppingCart :size="13" />转采购单
              </button>
              <button
                v-if="canManage && !['converted', 'cancelled'].includes(detail.status)"
                class="h-8 px-3 border border-input rounded-[var(--radius)] text-[12px] text-muted-foreground hover:text-danger hover:border-danger transition-colors cursor-pointer bg-transparent disabled:opacity-50"
                :disabled="busy" @click="handleCancel"
              >
                取消询价
              </button>
            </div>
          </div>
          <div v-if="detail.remark" class="mt-3 pt-3 border-t border-border text-[12px] text-muted-foreground leading-relaxed">{{ detail.remark }}</div>
          <div v-if="detail.convertedPurchaseOrderId" class="mt-2 text-[12px] text-[var(--success)] flex items-center gap-1.5">
            <CheckCircle2 :size="13" />已生成采购单 #{{ detail.convertedPurchaseOrderId }}（可在采购订单页查看）
          </div>
        </div>

        <!-- 询价行 -->
        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div class="px-4 py-2.5 border-b border-border flex items-center justify-between">
            <h2 class="text-[13px] font-semibold text-foreground">询价行（报价颗粒度 · 规格快照）</h2>
            <span class="text-[11px] text-muted-foreground">共 {{ detail.items.length }} 行</span>
          </div>
          <div class="overflow-x-auto">
            <table class="w-full border-collapse">
              <thead>
                <tr class="bg-[var(--subtle)] border-b border-border">
                  <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">#</th>
                  <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">物料</th>
                  <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium">数量 / 单位</th>
                  <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">规格快照</th>
                  <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">备注</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="it in detail.items" :key="it.rfqItemId" class="border-b border-border last:border-0 align-top">
                  <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ it.lineNo }}</td>
                  <td class="px-3 py-2.5">
                    <div class="text-[12px] font-medium text-foreground">{{ it.materialName }}</div>
                    <div class="text-[11px] font-mono-tnum text-muted-foreground">{{ it.materialCode }}</div>
                  </td>
                  <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum text-foreground whitespace-nowrap">{{ fmtQty(it.quantity) }} {{ it.unit || '' }}</td>
                  <td class="px-3 py-2.5 text-[11.5px] text-muted-foreground max-w-[420px] leading-relaxed">{{ specText(it.specJson) }}</td>
                  <td class="px-3 py-2.5 text-[11.5px] text-muted-foreground">{{ it.remark || '—' }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>

        <!-- 比价看板 -->
        <div v-if="compare && compare.suppliers.length > 0" class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div class="px-4 py-2.5 border-b border-border flex items-center justify-between flex-wrap gap-2">
            <h2 class="text-[13px] font-semibold text-foreground">比价看板（按首单 {{ fmtQty(compare.firstBatchQty) }} 套 / 年返 {{ fmtQty(compare.annualQty) }} 套取阶梯价）</h2>
            <span class="text-[11px] text-muted-foreground">单套价 = Σ 分项取档单价 × 单套用量</span>
          </div>
          <div class="overflow-x-auto">
            <table class="w-full border-collapse">
              <thead>
                <tr class="bg-[var(--subtle)] border-b border-border">
                  <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">供应商</th>
                  <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium">首单单套价</th>
                  <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium">首单合计</th>
                  <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium">年返单套价</th>
                  <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium">年返合计</th>
                  <th class="text-center text-[11px] text-muted-foreground px-3 py-2 font-medium">交期</th>
                  <th class="text-center text-[11px] text-muted-foreground px-3 py-2 font-medium">报价有效期</th>
                  <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium">商务条款</th>
                  <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium">操作</th>
                </tr>
              </thead>
              <tbody>
                <tr
                  v-for="s in compare.suppliers"
                  :key="s.quoteId"
                  :class="['border-b border-border last:border-0', s.isAwarded ? 'bg-[color-mix(in_oklch,var(--success)_7%,transparent)]' : '']"
                >
                  <td class="px-3 py-2.5">
                    <div class="flex items-center gap-1.5 flex-wrap">
                      <span class="text-[12.5px] font-medium text-foreground">{{ s.supplierName }}</span>
                      <span v-if="s.isLowest" class="inline-flex items-center px-1.5 py-0.5 rounded text-[10px] font-medium bg-[color-mix(in_oklch,var(--success)_16%,transparent)] text-[var(--success)]">首单最低</span>
                      <span v-if="s.isAwarded" class="inline-flex items-center px-1.5 py-0.5 rounded text-[10px] font-medium bg-primary-soft text-[var(--primary-soft-fg)]">已中标</span>
                      <span v-if="s.status === 'rejected'" class="inline-flex items-center px-1.5 py-0.5 rounded text-[10px] font-medium bg-muted text-muted-foreground">未中标</span>
                      <span v-if="s.status === 'invited'" class="inline-flex items-center px-1.5 py-0.5 rounded text-[10px] font-medium bg-muted text-muted-foreground">待报价</span>
                    </div>
                  </td>
                  <td class="px-3 py-2.5 text-[13px] text-right font-mono-tnum font-semibold" :class="s.isLowest ? 'text-[var(--success)]' : 'text-foreground'">{{ fmtPrice(s.perSetPrice) }}</td>
                  <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum text-foreground">{{ fmtPrice(s.firstBatchTotal) }}</td>
                  <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum text-foreground">{{ fmtPrice(s.annualPerSetPrice) }}</td>
                  <td class="px-3 py-2.5 text-[12px] text-right font-mono-tnum text-foreground">{{ fmtPrice(s.annualTotal) }}</td>
                  <td class="px-3 py-2.5 text-[12px] text-center font-mono-tnum text-muted-foreground">{{ s.deliveryDays != null ? `${s.deliveryDays} 天` : '—' }}</td>
                  <td class="px-3 py-2.5 text-[12px] text-center font-mono-tnum text-muted-foreground">{{ fmtDate(s.validUntil) }}</td>
                  <td class="px-3 py-2.5 text-[11px] text-muted-foreground">
                    {{ s.taxIncluded ? '含税' : '未含税' }} · {{ s.freightIncluded ? '含运费' : '未含运费' }}
                  </td>
                  <td class="px-3 py-2.5 text-right">
                    <button
                      v-if="canManage && !s.isAwarded && s.status !== 'invited' && s.status !== 'rejected' && detail.status !== 'converted' && detail.status !== 'cancelled'"
                      class="inline-flex items-center gap-1 h-7 px-2.5 rounded-[var(--radius)] bg-primary text-primary-foreground text-[11px] font-medium hover:brightness-105 transition-all cursor-pointer border-0 disabled:opacity-50"
                      :disabled="busy" @click="handleAward(s)"
                    >
                      <Award :size="12" />定标
                    </button>
                    <span v-else-if="s.isAwarded" class="text-[11px] text-[var(--success)]">已定标</span>
                    <span v-else class="text-[11px] text-muted-foreground">—</span>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>

          <!-- 分项矩阵 -->
          <div class="px-4 py-2.5 border-t border-border">
            <h3 class="text-[12px] font-semibold text-foreground mb-2">分项对比（成本类型 × 供应商）</h3>
            <div class="overflow-x-auto">
              <table class="w-full border-collapse">
                <thead>
                  <tr class="border-b border-border">
                    <th class="text-left text-[11px] text-muted-foreground px-2 py-1.5 font-medium">物料 / 成本项</th>
                    <th v-for="s in compare.suppliers" :key="s.quoteId" class="text-right text-[11px] text-muted-foreground px-2 py-1.5 font-medium">{{ s.supplierName }}</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="(row, rIdx) in compare.rows" :key="`${row.rfqItemId}-${row.costType}`" class="border-b border-border last:border-0">
                    <td class="px-2 py-1.5">
                      <div class="text-[12px] text-foreground">{{ row.itemName }}</div>
                      <div class="text-[10.5px] text-muted-foreground">{{ row.materialName }} · {{ costTypeLabel[row.costType] || row.costType }}</div>
                    </td>
                    <td v-for="(s, sIdx) in compare.suppliers" :key="s.quoteId" class="px-2 py-1.5 text-right">
                      <template v-if="compareCell(rIdx, sIdx)">
                        <div class="text-[12px] font-mono-tnum text-foreground">{{ fmtPrice(compareCell(rIdx, sIdx)!.unitPrice) }}</div>
                        <div class="text-[10.5px] font-mono-tnum text-muted-foreground">单套 {{ fmtPrice(compareCell(rIdx, sIdx)!.perSetAmount) }}</div>
                      </template>
                      <span v-else class="text-[11px] text-muted-foreground">—</span>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <!-- 供应商报价明细 -->
        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div class="px-4 py-2.5 border-b border-border flex items-center justify-between">
            <h2 class="text-[13px] font-semibold text-foreground">供应商报价明细（拆项 + 阶梯价）</h2>
            <span class="text-[11px] text-muted-foreground">共 {{ detail.quotes.length }} 家</span>
          </div>

          <div v-if="detail.quotes.length === 0" class="px-4 py-8 text-center text-[12px] text-muted-foreground">
            尚未向供应商发出询价。
            <button v-if="canManage && detail.status === 'draft'" class="text-primary underline ml-1 cursor-pointer border-0 bg-transparent text-[12px]" @click="openSendDialog">发出询价</button>
          </div>

          <div v-else class="divide-y divide-border">
            <div v-for="q in detail.quotes" :key="q.quoteId" class="p-4">
              <div class="flex items-start justify-between gap-3 flex-wrap">
                <div>
                  <div class="flex items-center gap-2 flex-wrap">
                    <span class="text-[13px] font-semibold text-foreground">{{ q.supplierName }}</span>
                    <span :class="[
                      'inline-flex items-center px-2 py-0.5 rounded-full text-[10.5px] font-medium',
                      q.status === 'selected' ? 'bg-primary-soft text-[var(--primary-soft-fg)]'
                        : q.status === 'rejected' ? 'bg-muted text-muted-foreground'
                        : q.status === 'submitted' ? 'bg-[color-mix(in_oklch,var(--info)_14%,transparent)] text-[var(--info)]'
                        : 'bg-muted text-muted-foreground',
                    ]">{{ quoteStatusLabel[q.status] }}</span>
                    <span class="text-[11px] text-muted-foreground">
                      {{ q.taxIncluded ? '含税' : '未含税' }} · {{ q.freightIncluded ? '含运费' : '未含运费' }}
                      <template v-if="q.deliveryDays != null"> · 交期 {{ q.deliveryDays }} 天</template>
                      <template v-if="q.validUntil"> · 有效期至 {{ fmtDate(q.validUntil) }}</template>
                    </span>
                  </div>
                  <div v-if="q.quoteRemark" class="mt-1 text-[12px] text-muted-foreground leading-relaxed max-w-4xl">{{ q.quoteRemark }}</div>
                  <div class="mt-1 text-[11px] text-muted-foreground">邀价 {{ fmtTime(q.invitedAt) }} · 报价 {{ fmtTime(q.quotedAt) }}</div>
                </div>
                <div class="flex items-center gap-2">
                  <div class="text-right mr-2">
                    <div class="text-[10.5px] text-muted-foreground">首单合计</div>
                    <div class="text-[14px] font-semibold font-mono-tnum text-foreground">{{ fmtPrice(q.totalAmount) }}</div>
                  </div>
                  <button
                    v-if="canManage && canEditQuote"
                    class="h-7 px-2.5 rounded-[var(--radius)] border border-input text-[11px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent"
                    :disabled="busy" @click="openQuoteDialog(q.supplierId)"
                  >
                    {{ q.lines.length > 0 ? '修改报价' : '录入报价' }}
                  </button>
                  <button
                    v-if="canManage && q.status === 'submitted' && q.lines.length > 0 && detail.status !== 'converted' && detail.status !== 'cancelled'"
                    class="h-7 px-2.5 rounded-[var(--radius)] bg-primary text-primary-foreground text-[11px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
                    :disabled="busy" @click="handleAward(q)"
                  >
                    定标
                  </button>
                </div>
              </div>

              <div v-if="q.lines.length > 0" class="mt-3 overflow-x-auto">
                <table class="w-full border-collapse">
                  <thead>
                    <tr class="bg-[var(--subtle)] border-b border-border">
                      <th class="text-left text-[11px] text-muted-foreground px-2 py-1.5 font-medium">物料</th>
                      <th class="text-left text-[11px] text-muted-foreground px-2 py-1.5 font-medium">成本类型</th>
                      <th class="text-left text-[11px] text-muted-foreground px-2 py-1.5 font-medium">分项名称 / 说明</th>
                      <th class="text-right text-[11px] text-muted-foreground px-2 py-1.5 font-medium">基准单价</th>
                      <th class="text-right text-[11px] text-muted-foreground px-2 py-1.5 font-medium">单套用量</th>
                      <th class="text-left text-[11px] text-muted-foreground px-2 py-1.5 font-medium">阶梯价（数量档：单价）</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr v-for="l in q.lines" :key="l.quoteLineId" class="border-b border-border last:border-0 align-top">
                      <td class="px-2 py-1.5 text-[11.5px] font-mono-tnum text-muted-foreground whitespace-nowrap">
                        {{ detail.items.find(i => i.rfqItemId === l.rfqItemId)?.materialCode || `#${l.rfqItemId}` }}
                      </td>
                      <td class="px-2 py-1.5">
                        <span class="inline-flex items-center px-1.5 py-0.5 rounded text-[10.5px] font-medium bg-muted text-muted-foreground whitespace-nowrap">{{ costTypeLabel[l.costType] || l.costType }}</span>
                      </td>
                      <td class="px-2 py-1.5">
                        <div class="text-[12px] text-foreground">{{ l.itemName }}</div>
                        <div class="text-[10.5px] text-muted-foreground">{{ l.specText || '—' }}<template v-if="l.note"> · {{ l.note }}</template></div>
                      </td>
                      <td class="px-2 py-1.5 text-[12px] text-right font-mono-tnum text-foreground">{{ fmtPrice(l.unitPrice) }}</td>
                      <td class="px-2 py-1.5 text-[12px] text-right font-mono-tnum text-muted-foreground">{{ fmtQty(l.quantity) }}</td>
                      <td class="px-2 py-1.5">
                        <div v-if="l.tiers.length > 0" class="flex flex-wrap gap-1">
                          <span v-for="t in l.tiers" :key="t.tierId" class="inline-flex items-center px-1.5 py-0.5 rounded bg-muted text-[10.5px] font-mono-tnum text-foreground whitespace-nowrap">{{ tierText(t) }}</span>
                        </div>
                        <span v-else class="text-[11px] text-muted-foreground">—</span>
                      </td>
                    </tr>
                  </tbody>
                </table>
              </div>
              <div v-else class="mt-2 text-[12px] text-muted-foreground">已邀价，尚未录入分项报价。</div>
            </div>
          </div>
        </div>
      </template>

      <div v-else-if="!loading" class="bg-card border border-border rounded-[var(--radius-lg)] py-16 text-center text-[13px] text-muted-foreground">
        询价单不存在或加载失败
      </div>
    </div>

    <!-- 发送询价对话框 -->
    <Teleport to="body">
      <div v-if="sendOpen" class="fixed inset-0 z-50 flex items-center justify-center" @click.self="sendOpen = false">
        <div class="absolute inset-0 bg-black/40" />
        <div class="relative z-10 w-[520px] max-h-[80vh] overflow-y-auto bg-card border border-border rounded-[var(--radius-lg)] shadow-lg">
          <div class="flex items-center justify-between px-5 py-4 border-b border-border">
            <h3 class="text-[14px] font-semibold text-foreground">发出询价 · 选择邀价供应商</h3>
            <button class="p-1 rounded text-muted-foreground hover:text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer border-0 bg-transparent" @click="sendOpen = false"><X :size="14" /></button>
          </div>
          <div class="px-5 py-4 space-y-3">
            <div v-if="sendError" class="px-3 py-2 rounded-[var(--radius)] bg-[color-mix(in_oklch,var(--danger)_12%,transparent)] text-[var(--danger)] text-[12px]">{{ sendError }}</div>
            <div class="text-[12px] text-muted-foreground">至少选择 2~3 家供应商比价；发出后状态变为「已发出」，再逐家录入报价。</div>
            <div v-if="suppliers.length === 0" class="text-[12px] text-muted-foreground">暂无可选供应商（请先在供应商管理维护）。</div>
            <label
              v-for="s in suppliers"
              :key="s.supplierId"
              class="flex items-center gap-2.5 px-3 py-2 rounded-[var(--radius)] border border-border hover:bg-[var(--subtle)] cursor-pointer"
            >
              <input type="checkbox" class="w-3.5 h-3.5 accent-primary" :checked="sendSelection.includes(s.supplierId)" @change="toggleSendSupplier(s.supplierId)" />
              <div class="min-w-0 flex-1">
                <div class="text-[12.5px] text-foreground font-medium">{{ s.supplierName }}</div>
                <div class="text-[11px] font-mono-tnum text-muted-foreground">{{ s.supplierCode }} · {{ s.category ? categoryLabel[s.category] ?? s.category : '未分类' }}</div>
              </div>
            </label>
          </div>
          <div class="flex items-center justify-end gap-2 px-5 py-4 border-t border-border">
            <button class="h-8 px-4 text-[13px] border border-border rounded-[var(--radius)] text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="sendOpen = false">取消</button>
            <button class="h-8 px-4 text-[13px] bg-primary text-primary-foreground rounded-[var(--radius)] hover:brightness-105 transition-all cursor-pointer border-0 disabled:opacity-50" :disabled="busy" @click="handleSend">发出询价</button>
          </div>
        </div>
      </div>
    </Teleport>

    <!-- 录入报价对话框 -->
    <Teleport to="body">
      <div v-if="quoteOpen" class="fixed inset-0 z-50 flex items-center justify-center" @click.self="quoteOpen = false">
        <div class="absolute inset-0 bg-black/40" />
        <div class="relative z-10 w-[900px] max-h-[88vh] flex flex-col bg-card border border-border rounded-[var(--radius-lg)] shadow-lg">
          <div class="flex items-center justify-between px-5 py-4 border-b border-border shrink-0">
            <h3 class="text-[14px] font-semibold text-foreground">录入供应商分项报价（素体 / 模具 / 包装 + 阶梯价）</h3>
            <button class="p-1 rounded text-muted-foreground hover:text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer border-0 bg-transparent" @click="quoteOpen = false"><X :size="14" /></button>
          </div>
          <div class="px-5 py-4 space-y-4 overflow-y-auto">
            <div v-if="quoteError" class="px-3 py-2 rounded-[var(--radius)] bg-[color-mix(in_oklch,var(--danger)_12%,transparent)] text-[var(--danger)] text-[12px]">{{ quoteError }}</div>

            <div class="grid grid-cols-4 gap-3">
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1">供应商 <span class="text-danger">*</span></label>
                <select v-model.number="quoteForm.supplierId" class="w-full h-8 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" @change="onQuoteSupplierChange">
                  <option :value="null">请选择</option>
                  <option v-for="s in suppliers" :key="s.supplierId" :value="s.supplierId">{{ s.supplierName }}</option>
                </select>
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1">交期（天）</label>
                <input v-model.number="quoteForm.deliveryDays" type="number" min="0" class="w-full h-8 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
              <div>
                <label class="block text-[12px] font-medium text-foreground mb-1">报价有效期至</label>
                <input v-model="quoteForm.validUntil" type="date" class="w-full h-8 px-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              </div>
              <div class="flex items-end gap-4 pb-1.5">
                <label class="flex items-center gap-1.5 text-[12px] text-foreground cursor-pointer">
                  <input v-model="quoteForm.taxIncluded" type="checkbox" class="w-3.5 h-3.5 accent-primary" />含税
                </label>
                <label class="flex items-center gap-1.5 text-[12px] text-foreground cursor-pointer">
                  <input v-model="quoteForm.freightIncluded" type="checkbox" class="w-3.5 h-3.5 accent-primary" />含运费
                </label>
              </div>
            </div>

            <div>
              <label class="block text-[12px] font-medium text-foreground mb-1">报价说明（含不含模具摊销/税/运费等）</label>
              <textarea v-model="quoteForm.quoteRemark" rows="2" class="w-full px-3 py-2 text-[12px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
            </div>

            <div>
              <div class="flex items-center justify-between mb-1.5">
                <label class="text-[12px] font-medium text-foreground">分项报价行 <span class="text-danger">*</span></label>
                <button class="inline-flex items-center gap-1 text-[11px] text-primary hover:underline cursor-pointer border-0 bg-transparent" @click="addQuoteLine">
                  <Plus :size="11" />增加分项行
                </button>
              </div>
              <div class="space-y-3">
                <div v-for="(line, lIdx) in quoteForm.lines" :key="lIdx" class="border border-border rounded-[var(--radius)] p-3 space-y-2.5">
                  <div class="grid grid-cols-[1.2fr_0.8fr_1.2fr_0.7fr_0.6fr_28px] gap-2 items-center">
                    <select v-model.number="line.rfqItemId" class="h-7 px-1.5 text-[11.5px] border border-border rounded-[var(--radius)] bg-background text-foreground">
                      <option v-for="it in detail?.items ?? []" :key="it.rfqItemId" :value="it.rfqItemId">{{ it.materialName }}</option>
                    </select>
                    <select v-model="line.costType" class="h-7 px-1.5 text-[11.5px] border border-border rounded-[var(--radius)] bg-background text-foreground">
                      <option v-for="ct in COST_TYPES" :key="ct" :value="ct">{{ costTypeLabel[ct] }}</option>
                    </select>
                    <input v-model="line.itemName" placeholder="分项名称（如：PVC 公仔素体 含喷漆）" class="h-7 px-2 text-[11.5px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground" />
                    <input v-model.number="line.unitPrice" type="number" step="0.01" min="0" placeholder="基准单价" class="h-7 px-2 text-[11.5px] border border-border rounded-[var(--radius)] bg-background text-foreground" />
                    <input v-model.number="line.quantity" type="number" step="0.01" min="0" placeholder="单套用量" class="h-7 px-2 text-[11.5px] border border-border rounded-[var(--radius)] bg-background text-foreground" />
                    <button class="p-1 rounded text-muted-foreground hover:text-danger cursor-pointer border-0 bg-transparent" @click="removeQuoteLine(lIdx)"><Trash2 :size="13" /></button>
                  </div>
                  <div class="grid grid-cols-2 gap-2">
                    <input v-model="line.specText" placeholder="规格说明（如：PVC 素体 6cm 含磁吸）" class="h-7 px-2 text-[11.5px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground" />
                    <input v-model="line.note" placeholder="备注（如：含喷漆/移印加工费）" class="h-7 px-2 text-[11.5px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground" />
                  </div>
                  <div>
                    <div class="flex items-center justify-between mb-1">
                      <span class="text-[11px] text-muted-foreground">阶梯价（起量 ~ 止量，止量留空表示无上限）</span>
                      <button class="inline-flex items-center gap-1 text-[11px] text-primary hover:underline cursor-pointer border-0 bg-transparent" @click="addTier(line)"><Plus :size="10" />加一档</button>
                    </div>
                    <div class="space-y-1">
                      <div v-for="(t, tIdx) in line.tiers" :key="tIdx" class="grid grid-cols-[1fr_1fr_1fr_1fr_24px] gap-1.5 items-center">
                        <div class="text-[10.5px] text-muted-foreground">档 {{ tIdx + 1 }} 起量</div>
                        <input v-model.number="t.minQty" type="number" min="0" placeholder="起量" class="h-6 px-1.5 text-[11px] border border-border rounded-[var(--radius)] bg-background text-foreground" />
                        <input v-model="t.maxQty" type="text" placeholder="止量(空=∞)" class="h-6 px-1.5 text-[11px] border border-border rounded-[var(--radius)] bg-background text-foreground placeholder:text-muted-foreground" />
                        <input v-model.number="t.unitPrice" type="number" step="0.01" min="0" placeholder="单价" class="h-6 px-1.5 text-[11px] border border-border rounded-[var(--radius)] bg-background text-foreground" />
                        <button class="p-0.5 rounded text-muted-foreground hover:text-danger cursor-pointer border-0 bg-transparent" @click="removeTier(line, tIdx)"><X :size="12" /></button>
                      </div>
                    </div>
                  </div>
                </div>
                <div v-if="quoteForm.lines.length === 0" class="text-[12px] text-muted-foreground text-center py-4">暂无分项行，点击「增加分项行」开始录入。</div>
              </div>
            </div>
          </div>
          <div class="flex items-center justify-end gap-2 px-5 py-4 border-t border-border shrink-0">
            <button class="h-8 px-4 text-[13px] border border-border rounded-[var(--radius)] text-foreground hover:bg-[var(--subtle)] transition-colors cursor-pointer bg-transparent" @click="quoteOpen = false">取消</button>
            <button class="h-8 px-4 text-[13px] bg-primary text-primary-foreground rounded-[var(--radius)] hover:brightness-105 transition-all cursor-pointer border-0 disabled:opacity-50" :disabled="busy" @click="handleSubmitQuote">
              {{ busy ? '保存中...' : '保存报价' }}
            </button>
          </div>
        </div>
      </div>
    </Teleport>
  </div>
</template>
