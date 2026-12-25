<script setup lang="ts">
import { ref, onMounted, onActivated } from 'vue'
import { useRoute } from 'vue-router'
import { Search, Eye, Wallet, Warehouse, Ban, Truck } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import StatusBadge from '@/components/ui/StatusBadge.vue'
import Modal from '@/components/ui/Modal.vue'
import RelatedLinks from '@/components/app/RelatedLinks.vue'
import UserBadge from '@/components/app/UserBadge.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'
import { getOrders, getOrder, getOrderFulfillment, getFulfillmentDetail, getShops, getChannels, payOrder, pushWms, cancelOrder, pushShipment, activatePresale, type Order, type Shop, type Channel, type FulfillmentSummary, type FulfillmentDetail, type RelatedLink as RelatedLinkType } from '@/api'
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
    detailOpen.value = true
  } catch { /* ignore */ }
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
const statusLabel: Record<string, string> = { completed: '已完工', in_progress: '生产中', scheduled: '已排产', draft: '未排产' }

const payOpen = ref(false)
const payForm = ref({ id: 0, amount: 0 })
const cancelOpen = ref(false)
const cancelForm = ref({ id: 0, reason: '' })
const shipOpen = ref(false)
const shipForm = ref({ id: 0, trackingNo: '', carrier: '顺丰速运' })
const message = ref('')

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
    })
    rows.value = res.rows
    total.value = res.total
  } catch { rows.value = [] } finally { loading.value = false }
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
        <span class="ml-auto text-[11px] text-muted-foreground">共 {{ total }} 条</span>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <table class="w-full text-[12px]">
          <thead class="bg-muted text-muted-foreground"><tr>
            <th class="text-left px-4 py-2.5 font-medium">订单号</th><th class="text-left px-4 py-2.5 font-medium">平台订单号</th>
            <th class="text-left px-4 py-2.5 font-medium">店铺</th><th class="text-left px-4 py-2.5 font-medium">客户</th>
            <th class="text-right px-4 py-2.5 font-medium">订单金额</th><th class="text-left px-4 py-2.5 font-medium">状态</th>
            <th class="text-left px-4 py-2.5 font-medium">创建人</th><th class="text-left px-4 py-2.5 font-medium">下单时间</th><th class="text-right px-4 py-2.5 font-medium">操作</th>
          </tr></thead>
          <tbody>
            <tr v-if="loading"><td colspan="9" class="text-center py-8 text-muted-foreground">加载中...</td></tr>
            <tr v-else-if="rows.length === 0"><td colspan="9" class="text-center py-8 text-muted-foreground">暂无订单</td></tr>
            <tr v-for="r in rows" :key="r.orderId" class="border-t border-border hover:bg-[var(--subtle)]">
              <td class="px-4 py-2.5 font-mono-tnum">{{ r.orderNo }}</td>
              <td class="px-4 py-2.5 font-mono-tnum text-muted-foreground">{{ r.externalOrderNo }}</td>
              <td class="px-4 py-2.5">{{ shopName(r.shopId) }}</td>
              <td class="px-4 py-2.5">{{ maskText(r.customerName, perms.canViewSensitive) }}</td>
              <td class="px-4 py-2.5 text-right font-mono-tnum">{{ fmt(r.totalAmount) }}</td>
              <td class="px-4 py-2.5"><StatusBadge :value="r.status" :labels="statusLabels" /></td>
              <td class="px-4 py-2.5"><UserBadge :display="r.createdByDisplay" :name="r.createdByName" :dept="r.createdByDept" /></td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ r.orderDate?.slice(0, 16) }}</td>
              <td class="px-4 py-2.5">
                <div class="flex items-center justify-end gap-1">
                  <button title="详情" class="p-1 rounded text-muted-foreground hover:text-foreground hover:bg-muted cursor-pointer border-0 bg-transparent" @click="openDetail(r.orderId)"><Eye :size="14" /></button>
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
              <span>齐套状态：<b :class="fulfillmentDetail.overall.allComplete ? 'text-success' : 'text-destructive'">{{ fulfillmentDetail.overall.allComplete ? '全部齐套' : (fulfillmentDetail.overall.anyShortage ? '存在缺料' : '待确认') }}</b></span>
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
                  <template v-if="line.kitting.ok"><b :class="line.kitting.complete ? 'text-success' : 'text-destructive'">{{ fmtRate(line.kitting.rate) }}</b><span class="text-muted-foreground">（{{ line.kitting.satisfiedLines }}/{{ line.kitting.totalLines }} 项）</span></template>
                  <span v-else class="text-warning">不可用</span>
                </div>
                <div>
                  <span class="text-muted-foreground">排产：</span>
                  <template v-if="line.schedule.ok && line.schedule.hasSchedule">
                    <b>{{ statusLabel[line.schedule.timelineStatus || ''] || line.schedule.timelineStatus }}</b>
                    <span class="font-mono-tnum text-muted-foreground">{{ fmtDate(line.schedule.earliestStart) }} → {{ fmtDate(line.schedule.latestEnd) }}</span>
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

    <ProductDetailDrawer
      :open="productDrawerOpen"
      :product-id="productDrawerId"
      :title="productDrawerTitle"
      @close="productDrawerOpen = false"
    />
  </div>
</template>
