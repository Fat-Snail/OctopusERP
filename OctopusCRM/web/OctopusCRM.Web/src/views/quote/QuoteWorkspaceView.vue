<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ArrowLeft, Calculator, CheckCircle2, AlertTriangle, GitBranch, Plus, Trash2, RefreshCw, Clock, ShieldCheck, X, Ban, FileText } from '@lucide/vue'
import {
  getQuoteById, getQuoteVersions, getQuoteStatusLog, getQuoteApprovalLog,
  getQuotePrecheck, applyPrice, addQuoteItem, updateQuoteItem, deleteQuoteItem,
  activateQuote, reviseQuote, closeQuote, addItemsFromQuote,
} from '@/api/quote'
import type {
  QuoteDetail, QuoteVersionRow, QuoteStatusLogRow, QuoteApprovalLogRow, QuotePrecheck,
} from '@/api/quote/types'
import PageHeader from '@/components/app/PageHeader.vue'

const route = useRoute()
const router = useRouter()
const quoteId = Number(route.params.id)

const quote = ref<QuoteDetail | null>(null)
const versions = ref<QuoteVersionRow[]>([])
const statusLogs = ref<QuoteStatusLogRow[]>([])
const approvalLogs = ref<QuoteApprovalLogRow[]>([])
const precheck = ref<QuotePrecheck | null>(null)
const loading = ref(false)
const errorMsg = ref('')
const actionMsg = ref('')
const confirmCloseReason = ref('')

const showAddItem = ref(false)
const newItem = ref({ productName: '', quantity: 1, unitPrice: 0, spec: '', unit: '个', plmProductId: null as number | null, skuCode: '', isNonStandard: false })

const isDraft = computed(() => quote.value?.status === 'draft')
const canRevise = computed(() => quote.value?.status === 'active' || quote.value?.status === 'superseded')
const statusLabel: Record<string, string> = { draft: '草稿', active: '已激活', superseded: '已取代', closed: '已关闭' }
const approvalLabel: Record<string, string> = { none: '未提交', auto_passed: '规则内自动通过', pending: '审批中', approved: '已批准', rejected: '已驳回' }

const fmt = (v: number | null | undefined) => v == null ? '—' : new Intl.NumberFormat('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(v)
const pct = (v: number | null | undefined) => v == null ? '—' : `${(v * 100).toFixed(1)}%`

async function loadAll() {
  loading.value = true
  errorMsg.value = ''
  try {
    const [q, v, s, a, p] = await Promise.all([
      getQuoteById(quoteId), getQuoteVersions(quoteId), getQuoteStatusLog(quoteId),
      getQuoteApprovalLog(quoteId), getQuotePrecheck(quoteId),
    ])
    quote.value = q
    versions.value = v
    statusLogs.value = s
    approvalLogs.value = a
    precheck.value = p
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
  } finally {
    loading.value = false
  }
}

async function doPrice() {
  try {
    const result = await applyPrice(quoteId)
    actionMsg.value = `取价完成：${result.priceListName ?? '默认'}，共 ${result.lines.length} 行`
    await loadAll()
  } catch (e) { actionMsg.value = e instanceof Error ? e.message : '取价失败' }
}

async function doAddItem() {
  if (!newItem.value.productName.trim()) { actionMsg.value = '请填写产品名称'; return }
  try {
    const r = await addQuoteItem(quoteId, {
      productName: newItem.value.productName, quantity: Number(newItem.value.quantity),
      unitPrice: Number(newItem.value.unitPrice), spec: newItem.value.spec || undefined,
      unit: newItem.value.unit || undefined, plmProductId: newItem.value.plmProductId ?? undefined,
      skuCode: newItem.value.skuCode || undefined,
    })
    actionMsg.value = r.warning ?? '明细已添加'
    showAddItem.value = false
    newItem.value = { productName: '', quantity: 1, unitPrice: 0, spec: '', unit: '个', plmProductId: null, skuCode: '', isNonStandard: false }
    await loadAll()
  } catch (e) { actionMsg.value = e instanceof Error ? e.message : '添加失败' }
}

async function doUpdateItem(itemId: number, field: 'quantity' | 'unitPrice' | 'isNonStandard', value: number | boolean) {
  try {
    await updateQuoteItem(itemId, { [field]: value })
    await loadAll()
  } catch (e) { actionMsg.value = e instanceof Error ? e.message : '更新失败' }
}

async function doDeleteItem(itemId: number) {
  try { await deleteQuoteItem(itemId); await loadAll() }
  catch (e) { actionMsg.value = e instanceof Error ? e.message : '删除失败' }
}

async function doActivate() {
  try {
    const r = await activateQuote(quoteId)
    actionMsg.value = r.activated ? '报价已激活' : `已提交审批（审批角色：${r.approverRole ?? '管理员'}）`
    await loadAll()
  } catch (e) { actionMsg.value = e instanceof Error ? e.message : '激活失败' }
}

async function doRevise() {
  try {
    const r = await reviseQuote(quoteId)
    actionMsg.value = `已生成 R${r.revisionNo} 修订版`
    router.push(`/quote/${r.quoteId}`)
  } catch (e) { actionMsg.value = e instanceof Error ? e.message : '修订失败' }
}

async function doClose() {
  if (!confirmCloseReason.value.trim()) { actionMsg.value = '请填写关闭原因'; return }
  try {
    await closeQuote(quoteId, confirmCloseReason.value)
    actionMsg.value = '报价已关闭'
    await loadAll()
  } catch (e) { actionMsg.value = e instanceof Error ? e.message : '关闭失败' }
}

onMounted(loadAll)
</script>

<template>
  <div>
    <PageHeader :title="`报价工作台 ${quote?.quoteCode ?? ''} R${quote?.revisionNo ?? '-'}`" sub="草稿可编辑 · 激活只读 · 修订留版本 · 关闭终态">
      <template #actions>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] flex items-center gap-1 cursor-pointer bg-transparent hover:bg-subtle" @click="router.push('/quote')">
          <ArrowLeft :size="12" />返回列表
        </button>
      </template>
    </PageHeader>

    <div v-if="loading" class="p-8 text-center text-[13px] text-muted-foreground">加载中...</div>
    <div v-else-if="errorMsg" class="p-8 text-center text-[13px] text-[var(--danger)]">{{ errorMsg }}</div>

    <div v-else-if="quote" class="p-5 space-y-4">
      <div v-if="actionMsg" class="flex items-center justify-between px-3 py-2 rounded-[var(--radius)] bg-[var(--subtle)] text-[12px] text-foreground">
        <span>{{ actionMsg }}</span>
        <button class="border-0 bg-transparent cursor-pointer text-muted-foreground" @click="actionMsg = ''"><X :size="12" /></button>
      </div>

      <!-- 头部状态条 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] px-4 py-3 flex flex-wrap items-center gap-4">
        <div>
          <div class="text-[11px] text-muted-foreground">客户</div>
          <div class="text-[13px] text-foreground font-medium">{{ quote.customerName }}</div>
        </div>
        <div>
          <div class="text-[11px] text-muted-foreground">生命周期</div>
          <span class="inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium bg-[var(--subtle)]">{{ statusLabel[quote.status] }}</span>
        </div>
        <div>
          <div class="text-[11px] text-muted-foreground">审批</div>
          <span class="text-[12px]">{{ approvalLabel[quote.approvalStatus] }}</span>
        </div>
        <div>
          <div class="text-[11px] text-muted-foreground">总额</div>
          <div class="text-[15px] font-semibold text-foreground">{{ quote.currency }} {{ fmt(quote.totalAmount) }}</div>
        </div>
        <div class="ml-auto flex gap-2 flex-wrap">
          <button v-if="isDraft" class="h-8 px-3 rounded-[var(--radius)] border border-input text-[12px] flex items-center gap-1 cursor-pointer bg-transparent hover:bg-subtle" @click="doPrice"><Calculator :size="12" />取价</button>
          <button v-if="isDraft" class="h-8 px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] flex items-center gap-1 cursor-pointer border-0" @click="doActivate"><CheckCircle2 :size="12" />激活</button>
          <button v-if="canRevise" class="h-8 px-3 rounded-[var(--radius)] border border-input text-[12px] flex items-center gap-1 cursor-pointer bg-transparent hover:bg-subtle" @click="doRevise"><GitBranch :size="12" />修订</button>
          <button v-if="quote.status !== 'closed'" class="h-8 px-3 rounded-[var(--radius)] border border-input text-[12px] flex items-center gap-1 cursor-pointer bg-transparent hover:bg-subtle" @click="confirmCloseReason = '客户拒绝'">关闭</button>
        </div>
      </div>

      <div v-if="quote.status === 'closed'" class="px-3 py-2 rounded-[var(--radius)] bg-[var(--subtle)] text-[12px] flex items-center gap-2">
        <Ban :size="13" />已关闭（{{ quote.closeReason }}），不可再修订或激活
      </div>

      <!-- 三段式规则面板：能不能报 / 按什么价报 / 需要谁批 -->
      <div v-if="precheck" class="grid grid-cols-1 lg:grid-cols-3 gap-3">
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3">
          <div class="flex items-center gap-1.5 text-[12px] font-medium mb-2"><ShieldCheck :size="13" />能不能报</div>
          <div v-if="precheck.canSubmit" class="text-[11px] text-[var(--success)]">✓ 校验通过，可以提交激活</div>
          <div v-for="b in precheck.blockers" :key="b" class="text-[11px] text-[var(--danger)] flex items-start gap-1"><AlertTriangle :size="11" class="mt-0.5 shrink-0" />{{ b }}</div>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3">
          <div class="flex items-center gap-1.5 text-[12px] font-medium mb-2"><Calculator :size="13" />按什么价报</div>
          <div class="text-[11px] text-muted-foreground">总额 {{ fmt(precheck.totalAmount) }} · 成本 {{ fmt(precheck.totalCost) }} · 毛利率 {{ pct(precheck.marginRate) }}</div>
          <div class="text-[11px] text-muted-foreground mt-1">金额取价目表标准价，明细下方标注来源</div>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3">
          <div class="flex items-center gap-1.5 text-[12px] font-medium mb-2"><Clock :size="13" />需要谁批</div>
          <div v-if="precheck.requiresApproval" class="text-[11px] text-[var(--warning)]">
            命中规则，需 {{ precheck.approverRole ?? '管理员' }} 审批
            <div v-for="r in precheck.matchedRules" :key="r" class="text-[10px] text-muted-foreground mt-0.5">· {{ r }}</div>
          </div>
          <div v-else class="text-[11px] text-[var(--success)]">✓ 规则内自动通过，无需审批</div>
        </div>
      </div>

      <!-- 明细表 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="px-3 py-2.5 flex items-center justify-between border-b border-border">
          <span class="text-[12px] font-medium">报价明细（{{ quote.items.length }}）</span>
          <div v-if="isDraft" class="flex gap-2">
            <button class="h-7 px-2 rounded-[var(--radius)] border border-input text-[11px] cursor-pointer bg-transparent hover:bg-subtle" @click="showAddItem = !showAddItem">+ 添加产品</button>
          </div>
        </div>

        <div v-if="showAddItem && isDraft" class="px-3 py-3 bg-[var(--subtle)] flex flex-wrap gap-2 items-end border-b border-border">
          <label class="text-[11px]">产品名称<input v-model="newItem.productName" class="block h-7 mt-1 px-2 w-[150px] rounded-[var(--radius)] border border-input bg-background text-[11px]" /></label>
          <label class="text-[11px]">SKU<input v-model="newItem.skuCode" class="block h-7 mt-1 px-2 w-[110px] rounded-[var(--radius)] border border-input bg-background text-[11px]" /></label>
          <label class="text-[11px]">数量<input v-model.number="newItem.quantity" type="number" class="block h-7 mt-1 px-2 w-[70px] rounded-[var(--radius)] border border-input bg-background text-[11px]" /></label>
          <label class="text-[11px]">单价<input v-model.number="newItem.unitPrice" type="number" class="block h-7 mt-1 px-2 w-[90px] rounded-[var(--radius)] border border-input bg-background text-[11px]" /></label>
          <label class="text-[11px]">规格<input v-model="newItem.spec" class="block h-7 mt-1 px-2 w-[110px] rounded-[var(--radius)] border border-input bg-background text-[11px]" /></label>
          <button class="h-7 px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[11px] cursor-pointer border-0" @click="doAddItem">添加</button>
        </div>

        <table class="w-full border-collapse">
          <thead>
            <tr class="text-[11px] text-muted-foreground bg-[var(--subtle)]">
              <th class="text-left px-3 py-2 font-medium">产品 / SKU</th>
              <th class="text-right px-2 py-2 font-medium">数量</th>
              <th class="text-right px-2 py-2 font-medium">标准价</th>
              <th class="text-right px-2 py-2 font-medium">折扣</th>
              <th class="text-right px-2 py-2 font-medium">报价单价</th>
              <th class="text-right px-2 py-2 font-medium">成本</th>
              <th class="text-right px-2 py-2 font-medium">毛利率</th>
              <th class="text-left px-2 py-2 font-medium">来源</th>
              <th class="text-right px-3 py-2 font-medium">小计</th>
              <th v-if="isDraft" class="px-2 py-2"></th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="item in quote.items" :key="item.itemId" class="border-t border-border text-[11px]"
                :class="item.costPrice && item.unitPrice < item.costPrice ? 'bg-[color-mix(in_oklch,var(--danger)_8%,transparent)]' : ''">
              <td class="px-3 py-2">
                <div>{{ item.productName }}</div>
                <div v-if="item.skuCode" class="text-[10px] text-muted-foreground font-mono">{{ item.skuCode }}</div>
                <div v-if="item.isNonStandard" class="text-[10px] text-[var(--warning)]">非标件</div>
              </td>
              <td class="px-2 py-2 text-right">
                <input v-if="isDraft" :value="item.quantity" type="number" step="0.01"
                  class="w-[62px] h-6 px-1 text-right rounded-[var(--radius)] border border-input bg-background text-[11px]"
                  @change="doUpdateItem(item.itemId, 'quantity', Number(($event.target as HTMLInputElement).value))" />
                <span v-else>{{ item.quantity }}</span>
              </td>
              <td class="px-2 py-2 text-right font-mono-tnum">{{ fmt(item.listPrice) }}</td>
              <td class="px-2 py-2 text-right">{{ pct(item.discountRate) }}</td>
              <td class="px-2 py-2 text-right">
                <input v-if="isDraft" :value="item.unitPrice" type="number" step="0.01"
                  class="w-[72px] h-6 px-1 text-right rounded-[var(--radius)] border border-input bg-background text-[11px]"
                  @change="doUpdateItem(item.itemId, 'unitPrice', Number(($event.target as HTMLInputElement).value))" />
                <span v-else class="font-mono-tnum">{{ fmt(item.unitPrice) }}</span>
              </td>
              <td class="px-2 py-2 text-right font-mono-tnum">{{ fmt(item.costPrice) }}</td>
              <td class="px-2 py-2 text-right" :class="item.marginRate != null && item.marginRate < 0 ? 'text-[var(--danger)]' : ''">{{ pct(item.marginRate) }}</td>
              <td class="px-2 py-2 text-[10px] text-muted-foreground">{{ item.priceSource === 'price_list' ? '价目表' : item.priceSource === 'negotiated' ? '议价' : '手工' }}</td>
              <td class="px-3 py-2 text-right font-mono-tnum">{{ fmt(item.amount) }}</td>
              <td v-if="isDraft" class="px-2 py-2 text-right">
                <button class="border-0 bg-transparent cursor-pointer text-[var(--danger)]" @click="doDeleteItem(item.itemId)"><Trash2 :size="12" /></button>
              </td>
            </tr>
            <tr v-if="quote.items.length === 0"><td :colspan="10" class="text-center py-8 text-muted-foreground">暂无明细，先「取价」或添加产品</td></tr>
          </tbody>
          <tfoot>
            <tr class="border-t border-border text-[11px] bg-[var(--subtle)]">
              <td colspan="8" class="px-3 py-2 text-right text-muted-foreground">标准价合计 {{ fmt(quote.subtotalAmount) }} · 优惠 {{ fmt(quote.discountAmount) }} · 毛利率 {{ pct(quote.totalMarginRate) }}</td>
              <td class="px-3 py-2 text-right font-semibold font-mono-tnum">{{ fmt(quote.totalAmount) }}</td>
              <td v-if="isDraft"></td>
            </tr>
          </tfoot>
        </table>
      </div>

      <!-- 关闭操作 -->
      <div v-if="quote.status !== 'closed'" class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex items-center gap-2">
        <input v-model="confirmCloseReason" placeholder="关闭原因（客户接受/拒绝/过期）" class="h-7 px-2 w-[240px] rounded-[var(--radius)] border border-input bg-background text-[11px]" />
        <button class="h-7 px-3 rounded-[var(--radius)] border border-input text-[11px] cursor-pointer bg-transparent hover:bg-subtle flex items-center gap-1" @click="doClose"><Ban :size="11" />关闭报价</button>
      </div>

      <!-- 版本历史 / 状态日志 / 审批记录 -->
      <div class="grid grid-cols-1 lg:grid-cols-3 gap-3">
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3">
          <div class="text-[12px] font-medium mb-2 flex items-center gap-1"><GitBranch :size="12" />版本历史</div>
          <div v-for="v in versions" :key="v.quoteId" class="text-[11px] py-1 flex items-center justify-between">
            <span class="cursor-pointer hover:underline" @click="router.push(`/quote/${v.quoteId}`)">R{{ v.revisionNo }} · {{ statusLabel[v.status] }}</span>
            <span class="text-[10px] text-muted-foreground">{{ v.createdAt?.slice(0,10) }}</span>
          </div>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3">
          <div class="text-[12px] font-medium mb-2 flex items-center gap-1"><RefreshCw :size="12" />状态流转</div>
          <div v-for="s in statusLogs" :key="s.id" class="text-[11px] py-1">
            <span class="text-muted-foreground">{{ s.createdAt?.slice(5,16) }}</span> {{ s.fromStatus ?? '—' }} → {{ s.toStatus }} <span class="text-[10px] text-muted-foreground">{{ s.reason }}</span>
          </div>
          <div v-if="statusLogs.length === 0" class="text-[11px] text-muted-foreground">暂无记录</div>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3">
          <div class="text-[12px] font-medium mb-2 flex items-center gap-1"><FileText :size="12" />审批记录</div>
          <div v-for="a in approvalLogs" :key="a.logId" class="text-[11px] py-1">
            {{ a.approverName ?? '系统' }} · {{ a.decision }} <span class="text-[10px] text-muted-foreground">{{ a.comment }}</span>
          </div>
          <div v-if="approvalLogs.length === 0" class="text-[11px] text-muted-foreground">暂无审批记录</div>
        </div>
      </div>
    </div>
  </div>
</template>
