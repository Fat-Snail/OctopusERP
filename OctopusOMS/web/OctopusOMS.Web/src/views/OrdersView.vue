<script setup lang="ts">
import { ref, computed, onMounted, onActivated } from 'vue'
import { useRoute } from 'vue-router'
import { Search, Eye, Wallet, Warehouse, Ban, Truck, GitMerge, GitBranch, History, Plus, Trash2 } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import StatusBadge from '@/components/ui/StatusBadge.vue'
import Modal from '@/components/ui/Modal.vue'
import RelatedLinks from '@/components/app/RelatedLinks.vue'
import UserBadge from '@/components/app/UserBadge.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'
import { getOrders, getOrder, getOrderFulfillment, getFulfillmentDetail, getShops, getChannels, payOrder, pushWms, cancelOrder, pushShipment, activatePresale, mergeOrders, splitOrder, getOrderLineage, getMergeCandidates, getOrderLocks, updateOrderFulfillmentDue, type Order, type OrderLineage, type OrderLockRow, type Shop, type Channel, type FulfillmentSummary, type FulfillmentDetail, type RelatedLink as RelatedLinkType } from '@/api'
import { useOmsPermsStore } from '@/store/modules/omsPerms'
import { maskText } from '@/utils/sensitive'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useCustomFilter } from '@/composables/useCustomFilter'
import { ORDER_FIELDS } from '@/lib/omsFilterFields'
import type { FilterGroup } from '@/lib/filterRules'

// 订单生命周期（支付/转正式/下推/取消）走 oms:order:manage；
// 发货回传是渠道动作，走 oms:channel:manage，两者不能混用一个开关。
const perms = useOmsPermsStore()

const rows = ref<Order[]>([])
const shops = ref<Shop[]>([])
const channels = ref<Channel[]>([])
const total = ref(0)
const loading = ref(false)
const pageNum = ref(1)
const pageSize = 20
// 多条件筛选：后端按所有条件叠加过滤，日期为含当日的闭区间
const route = useRoute()
const keywordFilter = ref(typeof route.query.keyword === 'string' ? route.query.keyword : '')
const statusFilter = ref<string | undefined>()
const channelFilter = ref<number | undefined>()
const shopFilter = ref<number | undefined>()
const dateFrom = ref('')
const dateTo = ref('')
const orderTypeFilter = ref<string | undefined>()
const createdByFilter = ref<number | undefined>()
const orderTypes = [
  { value: 'normal', label: '普通' },
  { value: 'presale', label: '预售' },
  { value: 'merged', label: '合单' },
  { value: 'split', label: '拆单' },
]
const detail = ref<Order | null>(null)
const detailOpen = ref(false)
const detailLocks = ref<OrderLockRow[]>([])

// ── 排序：表头单列时间排序（降序 → 升序 → 默认）+ 顶部组合排序样板 ──
type SortField = 'orderDate' | 'dueAt' | 'shippedAt' | 'completedAt'
const sortBy = ref<SortField | null>(null)
const sortDir = ref<'asc' | 'desc'>('desc')
const sortPreset = ref('')
const sortPresets = [
  { value: '', label: '默认排序（下单时间↓）' },
  { value: 'due-soon', label: '组合·最近到期（未履约优先）' },
  { value: 'due-late', label: '组合·最晚到期（未履约优先）' },
  { value: 'shipped-recent', label: '组合·最近履约（已履约优先）' },
]
function toggleSort(field: SortField) {
  sortPreset.value = ''
  if (sortBy.value !== field) { sortBy.value = field; sortDir.value = 'desc' }
  else if (sortDir.value === 'desc') sortDir.value = 'asc'
  else { sortBy.value = null; sortDir.value = 'desc' }
  pageNum.value = 1
  void load()
}
function sortMark(field: SortField) {
  if (sortBy.value !== field) return ''
  return sortDir.value === 'asc' ? '↑' : '↓'
}
function onSortPresetChange() {
  if (sortPreset.value) { sortBy.value = null; sortDir.value = 'desc' }
  pageNum.value = 1
  void load()
}
const isFulfilled = (r: Order) => !!r.shippedAt || r.status === 'shipped' || r.status === 'completed'
const isOverdue = (r: Order) => !!r.fulfillmentDueAt && !isFulfilled(r)
  && !['cancelled', 'refunded'].includes(r.status) && new Date(r.fulfillmentDueAt).getTime() < Date.now()

// 详情内调整履约截止时间
const dueEdit = ref('')
const dueSaving = ref(false)
function toLocalInput(v: string | null | undefined) {
  if (!v) return ''
  const d = new Date(v)
  if (Number.isNaN(d.getTime())) return ''
  const p = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}T${p(d.getHours())}:${p(d.getMinutes())}`
}
async function saveDue() {
  if (!detail.value) return
  dueSaving.value = true
  try {
    const dueAt = dueEdit.value ? new Date(dueEdit.value).toISOString() : null
    const updated = await updateOrderFulfillmentDue(detail.value.orderId, dueAt)
    detail.value = { ...detail.value, fulfillmentDueAt: updated.fulfillmentDueAt }
    message.value = '履约截止时间已更新'
    await load()
  } catch (e) { message.value = (e as Error).message } finally { dueSaving.value = false }
}
const fulfillment = ref<FulfillmentSummary | null>(null)
// YE-28 履约详情（齐套 + 排产），与基础履约解耦：取数失败仅隐藏卡片，不影响订单详情
const fulfillmentDetail = ref<FulfillmentDetail | null>(null)
const kittingLoading = ref(false)

// V2 P2：订单明细点击商品名 → PLM 详情抽屉（含 SKU 库存）
const productDrawerOpen = ref(false)
const productDrawerId = ref<number | null>(null)
const productDrawerTitle = ref('')

function openProduct(id: number | null | undefined, name?: string) {
  if (!id) return
  productDrawerId.value = id
  productDrawerTitle.value = name ?? ''
  productDrawerOpen.value = true
}

async function openDetail(id: number) {
  try {
    detail.value = await getOrder(id)
    fulfillment.value = await getOrderFulfillment(id)
    dueEdit.value = toLocalInput(detail.value?.fulfillmentDueAt)
    detailOpen.value = true
  } catch { /* ignore */ }
  void loadLineage(id)
  void getOrderLocks({ orderId: id, pageSize: 200 }).then(r => { detailLocks.value = r.rows }).catch(() => { detailLocks.value = [] })
  // YE-28：齐套/排产是增强信息，独立取数且失败静默降级
  fulfillmentDetail.value = null
  kittingLoading.value = true
  getFulfillmentDetail(id)
    .then(d => { fulfillmentDetail.value = d })
    .catch(() => { fulfillmentDetail.value = null })
    .finally(() => { kittingLoading.value = false })
}

const fmtRate = (v: number) => `${Math.round(v * 100)}%`
const fmtDate = (v: string | null) => v ? new Date(v).toLocaleDateString('zh-CN') : '—'
// 齐套总状态：无 BOM（totalLines=0）不能算「全部齐套」，需单独标出「未定义 BOM」
const kittingState = computed<{ text: string; cls: string }>(() => {
  const o = fulfillmentDetail.value?.overall
  if (!o) return { text: '待确认', cls: 'text-muted-foreground' }
  const lines = fulfillmentDetail.value?.lines ?? []
  const okCount = lines.filter(l => l.kitting.ok).length
  if (o.allComplete) return { text: '全部齐套', cls: 'text-success' }
  if (o.anyShortage) return { text: '存在缺料', cls: 'text-destructive' }
  if (o.noBomCount > 0) return o.noBomCount === okCount
    ? { text: '未定义 BOM', cls: 'text-muted-foreground' }
    : { text: '部分未定义 BOM', cls: 'text-muted-foreground' }
  if (o.degradedCount > 0) return { text: '部分系统数据不可用', cls: 'text-warning' }
  return { text: '待确认', cls: 'text-muted-foreground' }
})
const statusLabel: Record<string, string> = { completed: '已完工', in_progress: '生产中', scheduled: '已排产', draft: '未排产' }

const payOpen = ref(false)
const payForm = ref({ id: 0, amount: 0 })
const cancelOpen = ref(false)
const cancelForm = ref({ id: 0, reason: '' })
const shipOpen = ref(false)
const shipForm = ref({ id: 0, trackingNo: '', carrier: '顺丰速运' })
const message = ref('')

// ── 订单层人工拆合单与血缘追溯（复用 oms:order:manage，不新增页面/权限码） ──
const selectedIds = ref<number[]>([])
const canOperateOrder = (r: Order) =>
  perms.hasPerm('oms:order:manage') && ['created', 'paid'].includes(r.status) && !r.wmsOutboundOrderId
const toggleSelect = (id: number) => {
  const i = selectedIds.value.indexOf(id)
  if (i >= 0) selectedIds.value.splice(i, 1)
  else selectedIds.value.push(id)
}
const toggleSelectAll = () => {
  const ids = rows.value.filter(canOperateOrder).map(r => r.orderId)
  selectedIds.value = ids.every(id => selectedIds.value.includes(id)) ? [] : ids
}

const mergeOpen = ref(false)
const mergeReason = ref('')
const mergeCandidates = ref<Order[]>([])
const mergeSelected = ref<Order[]>([])
const mergeLoading = ref(false)
async function openMergeModal() {
  if (selectedIds.value.length < 2) return
  mergeReason.value = ''
  mergeCandidates.value = []
  mergeSelected.value = rows.value.filter(r => selectedIds.value.includes(r.orderId))
  mergeOpen.value = true
  try { mergeCandidates.value = await getMergeCandidates(selectedIds.value[0]) } catch { /* ignore */ }
}
function toggleCandidate(o: Order) {
  const i = selectedIds.value.indexOf(o.orderId)
  if (i >= 0) {
    selectedIds.value.splice(i, 1)
    mergeSelected.value = mergeSelected.value.filter(x => x.orderId !== o.orderId)
  } else {
    selectedIds.value.push(o.orderId)
    mergeSelected.value = [...mergeSelected.value, o]
  }
}
async function doMerge() {
  if (selectedIds.value.length < 2) return
  mergeLoading.value = true
  try {
    const res = await mergeOrders({
      orderIds: selectedIds.value,
      reason: mergeReason.value,
      clientRequestId: `UI-MERGE-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`,
    })
    message.value = `已合单：${res.map(o => o.orderNo).join('、')}`
    mergeOpen.value = false
    selectedIds.value = []
    await load()
  } catch (e) { message.value = (e as Error).message } finally { mergeLoading.value = false }
}

const splitOpen = ref(false)
const splitTarget = ref<Order | null>(null)
const splitReason = ref('')
const splitGroups = ref<{ itemIds: number[] }[]>([])
const splitLoading = ref(false)
async function openSplitModal(id: number) {
  splitReason.value = ''
  try {
    const o = await getOrder(id)
    splitTarget.value = o
    const ids = (o.items ?? []).map(i => i.itemId)
    const mid = Math.ceil(ids.length / 2)
    splitGroups.value = [{ itemIds: ids.slice(0, mid) }, { itemIds: ids.slice(mid) }]
    splitOpen.value = true
  } catch (e) { message.value = (e as Error).message }
}
function assignGroup(itemId: number, groupIdx: number) {
  splitGroups.value.forEach((g, i) => {
    g.itemIds = g.itemIds.filter(x => x !== itemId)
    if (i === groupIdx) g.itemIds.push(itemId)
  })
}
function addSplitGroup() { splitGroups.value.push({ itemIds: [] }) }
function removeSplitGroup(idx: number) {
  if (splitGroups.value.length <= 2) return
  const removed = splitGroups.value.splice(idx, 1)[0]
  splitGroups.value[0].itemIds.push(...removed.itemIds)
}
function groupItems(g: { itemIds: number[] }) {
  return (splitTarget.value?.items ?? []).filter(i => g.itemIds.includes(i.itemId))
}
function groupTotal(g: { itemIds: number[] }) {
  return groupItems(g).filter(i => !i.isGift).reduce((s, i) => s + Number(i.amount), 0)
}
const splitValid = computed(() => {
  const all = (splitTarget.value?.items ?? []).map(i => i.itemId)
  const groups = splitGroups.value.filter(g => g.itemIds.length > 0)
  const assigned = groups.flatMap(g => g.itemIds)
  return groups.length >= 2 && assigned.length === all.length && new Set(assigned).size === all.length
})
async function doSplit() {
  if (!splitTarget.value || !splitValid.value) return
  splitLoading.value = true
  try {
    const res = await splitOrder(splitTarget.value.orderId, {
      groups: splitGroups.value.filter(g => g.itemIds.length > 0).map(g => ({ itemIds: g.itemIds })),
      reason: splitReason.value,
      clientRequestId: `UI-SPLIT-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`,
    })
    message.value = `已拆单：${res.map(o => o.orderNo).join('、')}`
    splitOpen.value = false
    selectedIds.value = []
    await load()
  } catch (e) { message.value = (e as Error).message } finally { splitLoading.value = false }
}

const lineage = ref<OrderLineage[]>([])
const lineageLoading = ref(false)
async function loadLineage(id: number) {
  lineageLoading.value = true
  lineage.value = []
  try { lineage.value = await getOrderLineage(id) } catch { /* ignore */ } finally { lineageLoading.value = false }
}
function snapshotOf(l: OrderLineage) {
  try { return JSON.parse(l.snapshotJson) as { beforeTotal: number; afterTotal: number; beforePaid: number; afterPaid: number } }
  catch { return null }
}

const statusLabels: Record<string, string> = {
  created: '已创建', presale: '预售中', paid: '已支付', processing: '处理中', shipped: '已发货', completed: '已完成', cancelled: '已取消', refunded: '已退款', risk_hold: '风控待复核',
}

const filter = useCustomFilter({
  pageKey: 'oms-orders',
  tabPath: '/orders',
  onChanged: () => { pageNum.value = 1; void load() },
})

async function load() {
  loading.value = true
  try {
    const res = await getOrders({
      pageNum: pageNum.value, pageSize,
      status: statusFilter.value || undefined,
      shopId: shopFilter.value || undefined,
      keyword: keywordFilter.value.trim() || undefined,
      channelId: channelFilter.value || undefined,
      dateFrom: dateFrom.value || undefined,
      dateTo: dateTo.value || undefined,
      orderType: orderTypeFilter.value || undefined,
      createdBy: createdByFilter.value || undefined,
      rules: filter.rulesParam.value,
      sortBy: sortPreset.value ? undefined : (sortBy.value || undefined),
      sortDir: sortPreset.value ? undefined : (sortBy.value ? sortDir.value : undefined),
      sortPreset: sortPreset.value || undefined,
    })
    rows.value = res.rows
    total.value = res.total
  } catch { rows.value = [] } finally { loading.value = false }
}

const fmtDateTime = (v: string | null) => {
  if (!v) return '—'
  const d = new Date(v)
  if (Number.isNaN(d.getTime())) return v.slice(0, 19)
  const p = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`
}
/** 详情锁库汇总：静态数量与释放时间，不做动态倒计时。 */
const detailLockQty = computed(() => detailLocks.value.filter(l => l.status === 'held').reduce((s, l) => s + l.quantity, 0))
const detailReleaseTime = computed(() => {
  const expiring = detailLocks.value
    .filter(l => l.status === 'held' && l.expiresAt)
    .map(l => l.expiresAt!)
    .sort()
  return expiring.length ? fmtDateTime(expiring[0]) : (detailLockQty.value > 0 ? '履约持有' : '—')
})
function lockReleaseText(l: OrderLockRow): { text: string; tone: string } {
  if (l.status !== 'held') return { text: fmtDateTime(l.closedAt), tone: 'text-muted-foreground' }
  if (!l.expiresAt) return { text: '履约持有', tone: 'text-muted-foreground' }
  const tone = (l.overdueSeconds ?? 0) > 0 ? 'text-danger font-medium'
    : (l.remainingSeconds ?? Number.MAX_SAFE_INTEGER) <= 1800 ? 'text-warning font-medium' : 'text-foreground'
  return { text: fmtDateTime(l.expiresAt), tone }
}

async function countMatches(group: FilterGroup): Promise<number> {
  const rules = group.rules.length ? JSON.stringify(group) : undefined
  const res = await getOrders({ pageNum: 1, pageSize: 1, rules })
  return res.total
}

onActivated(load)

function shopName(id: number) { return shops.value.find(s => s.shopId === id)?.shopName ?? `#${id}` }

async function loadShops() {
  try { shops.value = await getShops(channelFilter.value || undefined) } catch { /* ignore */ }
}
async function onChannelChange() {
  shopFilter.value = undefined
  pageNum.value = 1
  await loadShops()
}
function resetFilters() {
  keywordFilter.value = ''
  statusFilter.value = undefined
  channelFilter.value = undefined
  shopFilter.value = undefined
  dateFrom.value = ''
  dateTo.value = ''
  orderTypeFilter.value = undefined
  createdByFilter.value = undefined
  sortBy.value = null
  sortDir.value = 'desc'
  sortPreset.value = ''
  pageNum.value = 1
  void loadShops()
  void load()
}

async function doPay() {
  try { await payOrder(payForm.value.id, Number(payForm.value.amount)); payOpen.value = false; await load() }
  catch (e) { message.value = (e as Error).message }
}
async function doPushWms(id: number) { try { await pushWms(id); await load() } catch (e) { message.value = (e as Error).message } }
async function doActivatePresale(id: number) { try { await activatePresale(id); await load() } catch (e) { message.value = (e as Error).message } }
async function doCancel() { try { await cancelOrder(cancelForm.value.id, cancelForm.value.reason); cancelOpen.value = false; await load() } catch (e) { message.value = (e as Error).message } }
async function doShip() { try { await pushShipment(shipForm.value.id, shipForm.value.trackingNo, shipForm.value.carrier); shipOpen.value = false; await load() } catch (e) { message.value = (e as Error).message } }
function fmt(v: number) { return Number(v ?? 0).toLocaleString('zh-CN', { minimumFractionDigits: 2 }) }

onMounted(async () => {
  try { channels.value = await getChannels() } catch { /* ignore */ }
  await loadShops()
  await load()
})
</script>

<template>
  <div>
    <PageHeader title="订单管理" system-badge="OMS" sub="渠道订单的查询、支付、下推 WMS 与发货" :meta="`共 ${total} 条订单 · 服务端白名单动态条件`" />
    <div class="p-5 space-y-3">
      <p v-if="message" class="text-[12px] text-danger">{{ message }}</p>
      <CustomFilterBar :filter="filter" :fields="ORDER_FIELDS" :count-matches="countMatches" />
      <div class="flex flex-wrap items-center gap-2 mb-4">
        <div class="relative">
          <Search class="absolute left-2 top-[7px] text-muted-foreground pointer-events-none" :size="13" />
          <input v-model="keywordFilter" placeholder="订单号/平台单号/客户/电话" class="h-8 pl-7 pr-3 w-[220px] rounded border border-border bg-card text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring" @keyup.enter="load" />
        </div>
        <select v-model.number="channelFilter" class="h-8 px-2 rounded border border-border bg-card text-[12px] min-w-[120px] cursor-pointer" @change="onChannelChange">
          <option :value="undefined">全部渠道</option>
          <option v-for="c in channels" :key="c.channelId" :value="c.channelId">{{ c.channelName }}</option>
        </select>
        <select v-model.number="shopFilter" class="h-8 px-2 rounded border border-border bg-card text-[12px] min-w-[140px] cursor-pointer">
          <option :value="undefined">全部店铺</option>
          <option v-for="s in shops" :key="s.shopId" :value="s.shopId">{{ s.shopName }}</option>
        </select>
        <select v-model="statusFilter" class="h-8 px-2 rounded border border-border bg-card text-[12px] min-w-[110px] cursor-pointer">
          <option :value="undefined">全部状态</option>
          <option v-for="(label, val) in statusLabels" :key="val" :value="val">{{ label }}</option>
        </select>
        <select v-model="orderTypeFilter" class="h-8 px-2 rounded border border-border bg-card text-[12px] min-w-[100px] cursor-pointer">
          <option :value="undefined">全部类型</option>
          <option v-for="t in orderTypes" :key="t.value" :value="t.value">{{ t.label }}</option>
        </select>
        <input v-model.number="createdByFilter" type="number" placeholder="业务员ID(李四=3)" title="UMC 用户 ID，如李四=3" class="h-8 px-2 rounded border border-border bg-card text-[12px] w-[130px]" @keyup.enter="load" />
        <input v-model="dateFrom" type="date" title="下单开始日期" class="h-8 px-2 rounded border border-border bg-card text-[12px] w-[132px]" />
        <span class="text-[11px] text-muted-foreground">至</span>
        <input v-model="dateTo" type="date" title="下单结束日期（含当日）" class="h-8 px-2 rounded border border-border bg-card text-[12px] w-[132px]" />
        <button class="flex items-center gap-1 h-8 px-3 rounded border border-border bg-card text-[12px] cursor-pointer" @click="load"><Search :size="13" /> 查询</button>
        <button class="h-8 px-3 rounded border border-border bg-card text-[12px] cursor-pointer text-muted-foreground" @click="resetFilters">重置</button>
        <select v-model="sortPreset" title="组合排序方案：一级按是否已履约，二级按履约截止/发货时间" class="h-8 px-2 rounded border border-border bg-card text-[12px] min-w-[170px] cursor-pointer" @change="onSortPresetChange">
          <option v-for="p in sortPresets" :key="p.value" :value="p.value">{{ p.label }}</option>
        </select>
        <button v-if="perms.hasPerm('oms:order:manage') && selectedIds.length >= 2" class="flex items-center gap-1 h-8 px-3 rounded bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="openMergeModal"><GitMerge :size="13" /> 合单（{{ selectedIds.length }}）</button>
        <span class="ml-auto text-[11px] text-muted-foreground">共 {{ total }} 条</span>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-x-auto">
        <table class="w-full text-[12px]">
          <thead class="bg-muted text-muted-foreground"><tr>
            <th v-if="perms.hasPerm('oms:order:manage')" class="w-8 px-2 py-2.5"><input type="checkbox" class="cursor-pointer" :checked="rows.filter(canOperateOrder).length > 0 && rows.filter(canOperateOrder).every(r => selectedIds.includes(r.orderId))" @change="toggleSelectAll" /></th>
            <th class="text-left px-4 py-2.5 font-medium">订单号</th><th class="text-left px-4 py-2.5 font-medium">平台订单号</th>
            <th class="text-left px-4 py-2.5 font-medium">店铺</th><th class="text-left px-4 py-2.5 font-medium">客户</th>
            <th class="text-right px-4 py-2.5 font-medium">订单金额</th><th class="text-left px-4 py-2.5 font-medium">状态</th>
            <th class="text-left px-4 py-2.5 font-medium">创建人</th>
            <th class="text-left px-4 py-2.5 font-medium whitespace-nowrap"><button class="inline-flex items-center gap-0.5 border-0 bg-transparent p-0 font-medium cursor-pointer hover:text-foreground" :class="sortBy === 'orderDate' ? 'text-foreground' : ''" title="点击排序：降序 → 升序 → 默认" @click="toggleSort('orderDate')">下单时间<span class="text-[10px]">{{ sortMark('orderDate') || '↕' }}</span></button></th>
            <th class="text-left px-4 py-2.5 font-medium whitespace-nowrap"><button class="inline-flex items-center gap-0.5 border-0 bg-transparent p-0 font-medium cursor-pointer hover:text-foreground" :class="sortBy === 'dueAt' ? 'text-foreground' : ''" title="点击排序：履约截止时间 降序 → 升序 → 默认" @click="toggleSort('dueAt')">履约截止<span class="text-[10px]">{{ sortMark('dueAt') || '↕' }}</span></button></th>
            <th class="text-left px-4 py-2.5 font-medium whitespace-nowrap"><button class="inline-flex items-center gap-0.5 border-0 bg-transparent p-0 font-medium cursor-pointer hover:text-foreground" :class="sortBy === 'shippedAt' ? 'text-foreground' : ''" title="点击排序：发货时间 降序 → 升序 → 默认" @click="toggleSort('shippedAt')">发货时间<span class="text-[10px]">{{ sortMark('shippedAt') || '↕' }}</span></button></th>
            <th class="text-left px-4 py-2.5 font-medium whitespace-nowrap"><button class="inline-flex items-center gap-0.5 border-0 bg-transparent p-0 font-medium cursor-pointer hover:text-foreground" :class="sortBy === 'completedAt' ? 'text-foreground' : ''" title="点击排序：完成时间 降序 → 升序 → 默认" @click="toggleSort('completedAt')">完成时间<span class="text-[10px]">{{ sortMark('completedAt') || '↕' }}</span></button></th>
            <th class="text-right px-4 py-2.5 font-medium">操作</th>
          </tr></thead>
          <tbody>
            <tr v-if="loading"><td :colspan="perms.hasPerm('oms:order:manage') ? 13 : 12" class="text-center py-8 text-muted-foreground">加载中...</td></tr>
            <tr v-else-if="rows.length === 0"><td :colspan="perms.hasPerm('oms:order:manage') ? 13 : 12" class="text-center py-8 text-muted-foreground">暂无订单</td></tr>
            <tr v-for="r in rows" :key="r.orderId" class="border-t border-border hover:bg-[var(--subtle)]">
              <td v-if="perms.hasPerm('oms:order:manage')" class="px-2 py-2.5"><input v-if="canOperateOrder(r)" type="checkbox" class="cursor-pointer" :checked="selectedIds.includes(r.orderId)" @change="toggleSelect(r.orderId)" /></td>
              <td class="px-4 py-2.5 font-mono-tnum">{{ r.orderNo }}<span v-if="r.orderType === 'merged' || r.orderType === 'split'" class="ml-1 text-[10px] px-1 rounded bg-primary-soft text-primary-soft-fg">{{ r.orderType === 'merged' ? '合' : '拆' }}</span></td>
              <td class="px-4 py-2.5 font-mono-tnum text-muted-foreground">{{ r.externalOrderNo }}</td>
              <td class="px-4 py-2.5">{{ shopName(r.shopId) }}</td>
              <td class="px-4 py-2.5">{{ maskText(r.customerName, perms.canViewSensitive) }}</td>
              <td class="px-4 py-2.5 text-right font-mono-tnum">{{ fmt(r.totalAmount) }}</td>
              <td class="px-4 py-2.5"><StatusBadge :value="r.status" :labels="statusLabels" /></td>
              <td class="px-4 py-2.5"><UserBadge :display="r.createdByDisplay" :name="r.createdByName" :dept="r.createdByDept" /></td>
              <td class="px-4 py-2.5 text-muted-foreground whitespace-nowrap">{{ r.orderDate?.slice(0, 16) }}</td>
              <td class="px-4 py-2.5 whitespace-nowrap">
                <span v-if="r.fulfillmentDueAt" class="font-mono-tnum" :class="isOverdue(r) ? 'text-danger font-medium' : 'text-muted-foreground'">{{ fmtDateTime(r.fulfillmentDueAt).slice(0, 16) }}</span>
                <span v-else class="text-muted-foreground">—</span>
                <span v-if="isOverdue(r)" class="ml-1 text-[10px] px-1 rounded bg-destructive/10 text-danger">超期</span>
              </td>
              <td class="px-4 py-2.5 text-muted-foreground whitespace-nowrap">{{ r.shippedAt ? fmtDateTime(r.shippedAt).slice(0, 16) : '—' }}</td>
              <td class="px-4 py-2.5 text-muted-foreground whitespace-nowrap">{{ r.completedAt ? fmtDateTime(r.completedAt).slice(0, 16) : '—' }}</td>
              <td class="px-4 py-2.5">
                <div class="flex items-center justify-end gap-1">
                  <button title="详情" class="p-1 rounded text-muted-foreground hover:text-foreground hover:bg-muted cursor-pointer border-0 bg-transparent" @click="openDetail(r.orderId)"><Eye :size="14" /></button>
                  <button v-if="canOperateOrder(r)" title="拆单" class="p-1 rounded text-muted-foreground hover:text-primary hover:bg-muted cursor-pointer border-0 bg-transparent" @click="openSplitModal(r.orderId)"><GitBranch :size="14" /></button>
                  <button v-if="r.status === 'created' && perms.hasPerm('oms:order:manage')" title="标记支付" class="p-1 rounded text-muted-foreground hover:text-[var(--success)] hover:bg-muted cursor-pointer border-0 bg-transparent" @click="payForm = { id: r.orderId, amount: Number(r.totalAmount) }; payOpen = true"><Wallet :size="14" /></button>
                  <button v-if="r.status === 'presale' && perms.hasPerm('oms:order:manage')" title="预售转正式" class="h-6 px-2 rounded text-[11px] border border-border bg-card cursor-pointer hover:text-primary" @click="doActivatePresale(r.orderId)">转正式</button>
                  <button v-if="r.status === 'paid' && perms.hasPerm('oms:order:manage')" title="下推 WMS" class="p-1 rounded text-muted-foreground hover:text-primary hover:bg-muted cursor-pointer border-0 bg-transparent" @click="doPushWms(r.orderId)"><Warehouse :size="14" /></button>
                  <button v-if="r.status === 'processing' && perms.hasPerm('oms:channel:manage')" title="发货回传" class="p-1 rounded text-muted-foreground hover:text-primary hover:bg-muted cursor-pointer border-0 bg-transparent" @click="shipForm = { id: r.orderId, trackingNo: '', carrier: '顺丰速运' }; shipOpen = true"><Truck :size="14" /></button>
                  <button v-if="['created', 'presale', 'paid', 'risk_hold'].includes(r.status) && perms.hasPerm('oms:order:manage')" title="取消" class="p-1 rounded text-muted-foreground hover:text-danger hover:bg-muted cursor-pointer border-0 bg-transparent" @click="cancelForm = { id: r.orderId, reason: '' }; cancelOpen = true"><Ban :size="14" /></button>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
        <div class="flex items-center justify-between px-4 py-2.5 border-t border-border text-[11px] text-muted-foreground">
          <span>第 {{ pageNum }} 页</span>
          <div class="flex gap-2">
            <button :disabled="pageNum <= 1" class="px-2 py-1 border border-border rounded disabled:opacity-40 cursor-pointer bg-card" @click="pageNum--; load()">上一页</button>
            <button :disabled="pageNum * pageSize >= total" class="px-2 py-1 border border-border rounded disabled:opacity-40 cursor-pointer bg-card" @click="pageNum++; load()">下一页</button>
          </div>
        </div>
      </div>
    </div>

    <!-- 详情 -->
    <Modal :open="detailOpen" :title="`订单 ${detail?.orderNo ?? ''}`" width="max-w-[720px]" @close="detailOpen = false">
      <div v-if="detail" class="space-y-4">
        <div class="grid grid-cols-2 gap-3 text-[12px]">
          <div><span class="text-muted-foreground">平台订单号：</span>{{ detail.externalOrderNo }}</div>
          <div><span class="text-muted-foreground">状态：</span><StatusBadge :value="detail.status" :labels="statusLabels" /></div>
          <div><span class="text-muted-foreground">订单类型：</span>{{ detail.orderType || 'normal' }}</div>
          <div><span class="text-muted-foreground">分配仓库：</span>{{ detail.warehouseCode || '—' }}</div>
          <div><span class="text-muted-foreground">客户：</span>{{ maskText(detail.customerName, perms.canViewSensitive) }}</div>
          <div><span class="text-muted-foreground">金额：</span>¥ {{ fmt(detail.totalAmount) }} / 已付 ¥ {{ fmt(detail.paidAmount) }}</div>
          <div><span class="text-muted-foreground">锁库数量：</span><span class="font-mono-tnum font-medium">{{ detailLockQty }} 件</span></div>
          <div><span class="text-muted-foreground">释放时间：</span><span class="font-mono-tnum">{{ detailReleaseTime }}</span></div>
          <div class="col-span-2 flex items-center gap-2 flex-wrap">
            <span class="text-muted-foreground">履约截止：</span>
            <template v-if="perms.hasPerm('oms:order:manage')">
              <input v-model="dueEdit" type="datetime-local" title="履约截止时间，可人工调整" class="h-7 px-1.5 rounded border border-border bg-card text-[12px]" />
              <button class="h-7 px-2 rounded bg-primary text-primary-foreground text-[11px] cursor-pointer border-0 disabled:opacity-50" :disabled="dueSaving" @click="saveDue">保存</button>
              <span v-if="isOverdue(detail)" class="text-[11px] text-danger">已超期</span>
            </template>
            <span v-else class="font-mono-tnum">{{ fmtDateTime(detail.fulfillmentDueAt ?? null) }}</span>
          </div>
        </div>
        <table class="w-full text-[12px]">
          <thead class="bg-muted text-muted-foreground"><tr><th class="text-left px-2 py-1.5">SKU</th><th class="text-left px-2 py-1.5">商品</th><th class="text-right px-2 py-1.5">数量</th><th class="text-right px-2 py-1.5">单价</th><th class="text-right px-2 py-1.5">小计</th></tr></thead>
          <tbody>
            <tr v-for="it in detail.items ?? []" :key="it.itemId" class="border-t border-border">
              <td class="px-2 py-1.5 font-mono-tnum">{{ it.channelSkuCode }}</td><td class="px-2 py-1.5"><button v-if="it.plmProductId" class="text-left text-primary hover:underline border-0 bg-transparent cursor-pointer p-0" @click="openProduct(it.plmProductId, it.productName)">{{ it.productName }}</button><span v-else>{{ it.productName }}</span><span v-if="it.isGift" class="ml-1 text-[10px] text-success">赠品</span></td>
              <td class="px-2 py-1.5 text-right font-mono-tnum">{{ it.quantity }}</td><td class="px-2 py-1.5 text-right font-mono-tnum">{{ fmt(it.unitPrice) }}</td>
              <td class="px-2 py-1.5 text-right font-mono-tnum">{{ fmt(it.amount) }}</td>
            </tr>
          </tbody>
        </table>
        <div v-if="fulfillment" class="rounded-md border border-border bg-subtle p-3 space-y-2">
          <p class="text-[12px] font-medium text-foreground">WMS 履约状态</p>
          <div class="grid grid-cols-2 gap-2 text-[12px]">
            <div><span class="text-muted-foreground">出库单：</span>{{ fulfillment.wmsOutboundOrderId ?? '—' }}</div>
            <div><span class="text-muted-foreground">承运商：</span>{{ fulfillment.carrier || '—' }}</div>
            <div><span class="text-muted-foreground">运单号：</span>{{ fulfillment.trackingNo || '—' }}</div>
            <div><span class="text-muted-foreground">轨迹状态：</span>{{ fulfillment.trackingStatus || '—' }}</div>
          </div>
          <RelatedLinks :links="fulfillment.links as RelatedLinkType[]" title="关联单据" />
        </div>
        <!-- 锁库凭证与追溯 -->
        <div class="rounded-md border border-border bg-subtle p-3 space-y-2">
          <div class="flex items-center justify-between">
            <p class="text-[12px] font-medium text-foreground flex items-center gap-1.5"><Warehouse :size="13" /> 锁库凭证</p>
            <span class="text-[10px] text-muted-foreground">可售 = 账面 − 锁定 − 在途</span>
          </div>
          <p v-if="detailLocks.length === 0" class="text-[11px] text-muted-foreground">暂无锁库凭证</p>
          <table v-else class="w-full text-[11px]">
            <thead class="text-muted-foreground"><tr>
              <th class="text-left py-1">SKU / 仓库</th><th class="text-right py-1">数量</th>
              <th class="text-left py-1">状态</th><th class="text-left py-1">释放时间</th>
              <th class="text-left py-1">归属公司 / 销售</th>
              <th class="text-left py-1">来源分组</th>
            </tr></thead>
            <tbody>
              <tr v-for="l in detailLocks" :key="l.lockId" class="border-t border-border">
                <td class="py-1 font-mono-tnum">{{ l.channelSkuCode }} · {{ l.warehouseCode }}</td>
                <td class="py-1 text-right font-mono-tnum">{{ l.quantity }}</td>
                <td class="py-1">{{ l.status }}</td>
                <td class="py-1 font-mono-tnum" :class="lockReleaseText(l).tone">{{ lockReleaseText(l).text }}</td>
                <td class="py-1 text-muted-foreground">{{ l.ownerCompany || '未知公司' }}<span v-if="l.salesName"> · {{ l.salesName }}</span></td>
                <td class="py-1 font-mono-tnum text-muted-foreground">{{ l.groupNo || '—' }}</td>
              </tr>
            </tbody>
          </table>
        </div>
        <!-- 拆合单血缘追溯 -->
        <div class="rounded-md border border-border bg-subtle p-3 space-y-2">
          <div class="flex items-center justify-between">
            <p class="text-[12px] font-medium text-foreground flex items-center gap-1.5"><History :size="13" /> 拆合单血缘</p>
            <span v-if="lineageLoading" class="text-[10px] text-muted-foreground">加载中…</span>
          </div>
          <p v-if="!lineageLoading && lineage.length === 0" class="text-[11px] text-muted-foreground">暂无拆合单记录</p>
          <div v-for="l in lineage" :key="l.lineageId" class="rounded border border-border bg-card p-2 space-y-1 text-[11px]">
            <div class="flex items-center gap-2 flex-wrap">
              <span class="px-1.5 rounded bg-primary-soft text-primary-soft-fg">{{ l.action === 'merge' ? '合单' : '拆单' }}</span>
              <span class="font-mono-tnum text-muted-foreground">{{ l.groupNo }}</span>
              <span class="ml-auto text-muted-foreground">{{ l.operatorName || `用户#${l.operatorId}` }} · {{ l.createdAt?.slice(0, 16) }}</span>
            </div>
            <div class="font-mono-tnum">{{ l.sourceOrderNos.join(' + ') }} → {{ l.resultOrderNos.join(' + ') }}</div>
            <div v-if="snapshotOf(l)" class="text-muted-foreground">
              金额守恒 ¥{{ fmt(snapshotOf(l)?.beforeTotal ?? 0) }} → ¥{{ fmt(snapshotOf(l)?.afterTotal ?? 0) }}
              · 已付守恒 ¥{{ fmt(snapshotOf(l)?.beforePaid ?? 0) }} → ¥{{ fmt(snapshotOf(l)?.afterPaid ?? 0) }}
            </div>
            <div v-if="l.reason" class="text-muted-foreground">原因：{{ l.reason }}</div>
          </div>
        </div>
        <!-- YE-28 物料齐套 + 排产时间轴 -->
        <div class="rounded-md border border-border bg-subtle p-3 space-y-2">
          <div class="flex items-center justify-between">
            <p class="text-[12px] font-medium text-foreground">物料齐套与排产</p>
            <span v-if="kittingLoading" class="text-[10px] text-muted-foreground">加载中…</span>
            <span v-else-if="fulfillmentDetail" class="text-[10px]"
              :class="fulfillmentDetail.overall.degradedCount > 0 ? 'text-warning' : 'text-muted-foreground'">
              {{ fulfillmentDetail.overall.degradedCount > 0 ? '部分系统数据不可用' : '数据已同步' }}
            </span>
          </div>
          <template v-if="fulfillmentDetail">
            <div class="flex items-center gap-3 text-[11px] flex-wrap">
              <span>齐套状态：<b :class="kittingState.cls">{{ kittingState.text }}</b></span>
              <span v-if="fulfillmentDetail.overall.earliestStart">计划开工：<b class="font-mono-tnum">{{ fmtDate(fulfillmentDetail.overall.earliestStart) }}</b></span>
              <span v-if="fulfillmentDetail.overall.latestEnd">计划完工：<b class="font-mono-tnum">{{ fmtDate(fulfillmentDetail.overall.latestEnd) }}</b></span>
            </div>
            <div v-for="line in fulfillmentDetail.lines" :key="line.skuCode" class="rounded border border-border bg-card p-2 space-y-1.5">
              <div class="flex items-center justify-between text-[11px]">
                <span class="font-medium">{{ line.productName }}</span>
                <span class="font-mono-tnum text-muted-foreground">{{ line.skuCode }} × {{ line.quantity }}</span>
              </div>
              <div class="grid grid-cols-2 gap-2 text-[11px]">
                <div>
                  <span class="text-muted-foreground">齐套率：</span>
                  <template v-if="line.kitting.ok">
                    <template v-if="line.kitting.totalLines === 0"><span class="text-muted-foreground">未定义 BOM</span></template>
                    <template v-else><b :class="line.kitting.complete ? 'text-success' : 'text-destructive'">{{ fmtRate(line.kitting.rate) }}</b><span class="text-muted-foreground">（{{ line.kitting.satisfiedLines }}/{{ line.kitting.totalLines }} 项）</span></template>
                  </template>
                  <span v-else class="text-warning">不可用</span>
                </div>
                <div>
                  <span class="text-muted-foreground">排产：</span>
                  <template v-if="line.schedule.ok && line.schedule.hasSchedule">
                    <b>{{ statusLabel[line.schedule.timelineStatus || ''] || line.schedule.timelineStatus }}</b>
                    <span class="font-mono-tnum text-muted-foreground ml-1">{{ fmtDate(line.schedule.earliestStart) }}<template v-if="line.schedule.latestEnd"> → {{ fmtDate(line.schedule.latestEnd) }}</template></span>
                  </template>
                  <span v-else class="text-muted-foreground">{{ line.schedule.ok ? '未排产' : '不可用' }}</span>
                </div>
              </div>
              <div v-if="line.kitting.shortages.length" class="rounded bg-destructive/10 p-1.5 text-[10px]">
                <span class="font-medium text-destructive">缺料清单：</span>
                <span v-for="(s, i) in line.kitting.shortages" :key="s.materialCode" class="mr-2">
                  {{ s.materialName }}（{{ s.materialCode }}）需 {{ s.required }}{{ s.unit }} / 可用 {{ s.available }}{{ s.unit }} / 缺 <b>{{ s.shortage }}{{ s.unit }}</b><span v-if="i < line.kitting.shortages.length - 1">；</span>
                </span>
              </div>
            </div>
          </template>
          <p v-else-if="!kittingLoading" class="text-[11px] text-muted-foreground">齐套/排产数据暂不可用，请稍后重试。</p>
        </div>
      </div>
    </Modal>

    <Modal :open="payOpen" title="标记支付" @close="payOpen = false">
      <label class="block text-[12px]">支付金额<input v-model.number="payForm.amount" type="number" min="0" step="0.01" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
      <template #footer>
        <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="payOpen = false">取消</button>
        <button class="px-3 py-1.5 bg-primary text-primary-foreground rounded text-[12px] cursor-pointer border-0" @click="doPay">确认</button>
      </template>
    </Modal>

    <Modal :open="cancelOpen" title="取消订单" @close="cancelOpen = false">
      <label class="block text-[12px]">取消原因<input v-model="cancelForm.reason" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
      <template #footer>
        <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="cancelOpen = false">返回</button>
        <button class="px-3 py-1.5 bg-destructive text-destructive-foreground rounded text-[12px] cursor-pointer border-0" @click="doCancel">确认取消</button>
      </template>
    </Modal>

    <Modal :open="shipOpen" title="发货回传" @close="shipOpen = false">
      <div class="space-y-3">
        <label class="block text-[12px]">快递单号<input v-model="shipForm.trackingNo" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
        <label class="block text-[12px]">快递公司<input v-model="shipForm.carrier" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
      </div>
      <template #footer>
        <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="shipOpen = false">取消</button>
        <button class="px-3 py-1.5 bg-primary text-primary-foreground rounded text-[12px] cursor-pointer border-0" @click="doShip">回传</button>
      </template>
    </Modal>

    <!-- 合单 -->
    <Modal :open="mergeOpen" title="订单合单" width="max-w-[640px]" @close="mergeOpen = false">
      <div class="space-y-3 text-[12px]">
        <p class="text-muted-foreground">仅支持同一店铺、买家、收货地址、仓库、币种与支付状态，且未下推 WMS 的订单。</p>
        <div class="rounded border border-border overflow-hidden">
          <div class="px-3 py-1.5 bg-muted text-[11px] font-medium">已选订单（{{ mergeSelected.length }}）</div>
          <div v-for="o in mergeSelected" :key="o.orderId" class="flex items-center justify-between px-3 py-1.5 border-t border-border">
            <span class="font-mono-tnum">{{ o.orderNo }} <span class="text-muted-foreground">{{ o.externalOrderNo }}</span></span>
            <span>¥{{ fmt(o.totalAmount) }} · 已付 ¥{{ fmt(o.paidAmount) }}</span>
          </div>
        </div>
        <div v-if="mergeCandidates.length" class="rounded border border-border overflow-hidden">
          <div class="px-3 py-1.5 bg-muted text-[11px] font-medium">同上下文候选（点击加入/移出）</div>
          <div v-for="o in mergeCandidates" :key="o.orderId" class="flex items-center justify-between px-3 py-1.5 border-t border-border">
            <label class="flex items-center gap-2 cursor-pointer">
              <input type="checkbox" :checked="selectedIds.includes(o.orderId)" @change="toggleCandidate(o)" />
              <span class="font-mono-tnum">{{ o.orderNo }}</span>
              <span class="text-muted-foreground">{{ maskText(o.customerName, perms.canViewSensitive) }}</span>
            </label>
            <span>¥{{ fmt(o.totalAmount) }} · {{ statusLabels[o.status] || o.status }}</span>
          </div>
        </div>
        <label class="block">合单原因<input v-model="mergeReason" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" placeholder="如：同买家同地址合并发货" /></label>
        <p class="text-[11px] text-muted-foreground">合计金额 ¥{{ fmt(mergeSelected.reduce((s, o) => s + Number(o.totalAmount), 0)) }} · 已付 ¥{{ fmt(mergeSelected.reduce((s, o) => s + Number(o.paidAmount), 0)) }}（守恒写入血缘）</p>
      </div>
      <template #footer>
        <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="mergeOpen = false">取消</button>
        <button :disabled="mergeLoading || selectedIds.length < 2" class="px-3 py-1.5 bg-primary text-primary-foreground rounded text-[12px] cursor-pointer border-0 disabled:opacity-50" @click="doMerge">确认合单</button>
      </template>
    </Modal>

    <!-- 拆单 -->
    <Modal :open="splitOpen" title="订单拆单" width="max-w-[680px]" @close="splitOpen = false">
      <div v-if="splitTarget" class="space-y-3 text-[12px]">
        <div class="flex items-center justify-between">
          <span class="font-mono-tnum">{{ splitTarget.orderNo }} · 原金额 ¥{{ fmt(splitTarget.totalAmount) }} · 已付 ¥{{ fmt(splitTarget.paidAmount) }}</span>
          <button class="flex items-center gap-1 h-7 px-2 rounded border border-border bg-card text-[11px] cursor-pointer" @click="addSplitGroup"><Plus :size="12" /> 新增分组</button>
        </div>
        <p class="text-muted-foreground">一期按整条明细归组，不切分单行数量；赠品随所在组走，已付金额按金额比例分摊（尾差归末组）。</p>
        <div class="grid grid-cols-2 gap-2">
          <div v-for="(g, gi) in splitGroups" :key="gi" class="rounded border border-border bg-subtle p-2 space-y-1">
            <div class="flex items-center justify-between">
              <span class="font-medium">分组 {{ gi + 1 }} · ¥{{ fmt(groupTotal(g)) }}</span>
              <button v-if="splitGroups.length > 2" title="删除分组（明细移入分组 1）" class="text-muted-foreground hover:text-danger border-0 bg-transparent cursor-pointer p-0" @click="removeSplitGroup(gi)"><Trash2 :size="12" /></button>
            </div>
            <div class="text-[11px] text-muted-foreground">{{ groupItems(g).length }} 条明细<template v-if="g.itemIds.length">：{{ groupItems(g).map(i => i.channelSkuCode).join('、') }}</template></div>
          </div>
        </div>
        <div class="rounded border border-border overflow-hidden">
          <div class="px-3 py-1.5 bg-muted text-[11px] font-medium">明细归属</div>
          <div v-for="it in splitTarget.items ?? []" :key="it.itemId" class="flex items-center justify-between gap-2 px-3 py-1.5 border-t border-border">
            <span class="truncate">{{ it.productName }} <span class="font-mono-tnum text-muted-foreground">{{ it.channelSkuCode }} × {{ it.quantity }}</span><span v-if="it.isGift" class="ml-1 text-success">赠品</span></span>
            <div class="flex items-center gap-2 shrink-0">
              <span class="font-mono-tnum">¥{{ fmt(it.amount) }}</span>
              <select class="h-7 px-1.5 rounded border border-border bg-card text-[11px]" :value="splitGroups.findIndex(g => g.itemIds.includes(it.itemId))" @change="assignGroup(it.itemId, Number(($event.target as HTMLSelectElement).value))">
                <option v-for="(g, gi) in splitGroups" :key="gi" :value="gi">分组 {{ gi + 1 }}</option>
              </select>
            </div>
          </div>
        </div>
        <label class="block">拆单原因<input v-model="splitReason" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" placeholder="如：按仓库/包裹拆分" /></label>
        <p v-if="!splitValid" class="text-[11px] text-danger">至少需要 2 个非空分组，且每条明细必须归入且仅归入一个分组。</p>
      </div>
      <template #footer>
        <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="splitOpen = false">取消</button>
        <button :disabled="splitLoading || !splitValid" class="px-3 py-1.5 bg-primary text-primary-foreground rounded text-[12px] cursor-pointer border-0 disabled:opacity-50" @click="doSplit">确认拆单</button>
      </template>
    </Modal>

    <ProductDetailDrawer
      :open="productDrawerOpen"
      :product-id="productDrawerId"
      :title="productDrawerTitle"
      @close="productDrawerOpen = false"
    />
  </div>
</template>
