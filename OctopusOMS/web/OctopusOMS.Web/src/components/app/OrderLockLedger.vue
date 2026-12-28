<script setup lang="ts">
import { ref, computed, onMounted } from 'vue'
import { RefreshCw, History, Clock, ShieldAlert, Unlock } from '@lucide/vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import Modal from '@/components/ui/Modal.vue'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'
import { useOmsPermsStore } from '@/store/modules/omsPerms'
import type { FilterField } from '@/lib/filterRules'
import {
  getOrderLocks, getOrderLockSummary, getOrderLockEvents,
  renewOrderLock, releaseOrderLocks, reconcileOrderLocks, expireOrderLocksNow,
  type OrderLockRow, type OrderLockSummary, type OrderLockEvent,
} from '@/api'

const perms = useOmsPermsStore()
const rows = ref<OrderLockRow[]>([])
const summary = ref<OrderLockSummary | null>(null)
const loading = ref(false)
const notice = ref('')

const eventOpen = ref(false)
const eventRows = ref<OrderLockEvent[]>([])
const eventTitle = ref('')
const eventLoading = ref(false)

const LOCK_FIELDS: FilterField[] = [
  { key: 'orderNo', label: '订单号', type: 'text' },
  { key: 'channelSkuCode', label: 'SKU 编码', type: 'text' },
  { key: 'warehouseCode', label: '仓库', type: 'text' },
  { key: 'status', label: '凭证状态', type: 'enum', options: [
    { value: 'held', label: '持有中' }, { value: 'consumed', label: '已兑现' },
    { value: 'released', label: '已释放' }, { value: 'transferred', label: '已转移' },
  ] },
  { key: 'orderStatus', label: '订单状态', type: 'enum', options: [
    { value: 'created', label: '已创建' }, { value: 'paid', label: '已支付' },
    { value: 'processing', label: '处理中' }, { value: 'cancelled', label: '已取消' },
    { value: 'shipped', label: '已发货' }, { value: 'completed', label: '已完成' },
  ] },
  { key: 'quantity', label: '锁定件数', type: 'number' },
  { key: 'ownerCompany', label: '订单归属公司', type: 'text' },
  { key: 'salesName', label: '销售人员', type: 'text' },
  { key: 'groupNo', label: '拆合单分组', type: 'text' },
  { key: 'releaseReason', label: '释放原因', type: 'text' },
]

const { filteredRows, ...filter } = useLocalCustomFilter({
  rows, fields: LOCK_FIELDS, pageKey: 'oms-order-locks', tabPath: '/inventory',
})

const statusLabel: Record<string, string> = {
  held: '持有中', consumed: '已兑现', released: '已释放', transferred: '已转移',
}
const reasonLabel: Record<string, string> = {
  order_cancelled: '作废取消', payment_timeout: '未付款超时', wms_consumed: '下推兑现',
  order_merged: '合单转移', order_split: '拆单转移', manual_release: '人工释放',
  reconcile_cancelled: '对账修复(作废)', reconcile_consumed: '对账修复(兑现)',
}

const kpis = computed(() => [
  { label: '当前锁定 SKU', value: String(summary.value?.heldSkuCount ?? 0), tone: 'text-foreground' },
  { label: '锁定件数', value: String(summary.value?.heldQty ?? 0), tone: 'text-foreground' },
  { label: '30 分钟内释放', value: String(summary.value?.expiringSoonQty ?? 0), tone: 'text-warning' },
  { label: '已逾期未释放', value: String(summary.value?.overdueQty ?? 0), tone: 'text-danger' },
  { label: '作废单占用', value: String(summary.value?.cancelledHeldQty ?? 0), tone: 'text-danger' },
])
const maxTopQty = computed(() => Math.max(1, ...(summary.value?.topSkus ?? []).map(s => s.quantity)))
const reasons = computed(() => Object.entries(summary.value?.byReason ?? {})
  .sort((a, b) => b[1] - a[1]).slice(0, 6))
const maxReasonQty = computed(() => Math.max(1, ...reasons.value.map(([, q]) => q)))

function fmtTime(v: string | null): string {
  if (!v) return '—'
  const d = new Date(v)
  if (Number.isNaN(d.getTime())) return v.slice(0, 19)
  const p = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`
}

/** 静态展示释放时间；紧急/逾期仅按加载时的服务端快照着色，不做秒级倒计时。 */
function releaseTime(row: OrderLockRow): { text: string; tone: string } {
  if (row.status !== 'held') return { text: fmtTime(row.closedAt), tone: 'text-muted-foreground' }
  if (!row.expiresAt) return { text: '履约持有（无释放时间）', tone: 'text-muted-foreground' }
  const tone = (row.overdueSeconds ?? 0) > 0
    ? 'text-danger font-medium'
    : (row.remainingSeconds ?? Number.MAX_SAFE_INTEGER) <= 1800 ? 'text-warning font-medium' : 'text-foreground'
  return { text: fmtTime(row.expiresAt), tone }
}

async function load() {
  loading.value = true
  try {
    const [list, s] = await Promise.all([
      getOrderLocks({ pageNum: 1, pageSize: 200 }),
      getOrderLockSummary(),
    ])
    rows.value = list.rows
    summary.value = s
  } catch (e) { notice.value = (e as Error).message } finally { loading.value = false }
}

async function openEvents(row: OrderLockRow) {
  eventTitle.value = `锁库事件 · ${row.orderNo} / ${row.channelSkuCode}`
  eventOpen.value = true
  eventLoading.value = true
  try { eventRows.value = await getOrderLockEvents({ lockId: row.lockId }) }
  finally { eventLoading.value = false }
}

async function doRenew(row: OrderLockRow) {
  try {
    await renewOrderLock(row.lockId, 30)
    notice.value = `已延长 ${row.orderNo} 的锁库到期时间 30 分钟`
    await load()
  } catch (e) { notice.value = (e as Error).message }
}

async function doRelease(row: OrderLockRow, cancelOrder = false) {
  try {
    const count = await releaseOrderLocks(row.orderId, {
      reason: cancelOrder ? 'order_cancelled' : 'manual_release', cancelOrder,
    })
    notice.value = `已释放 ${count} 条凭证${cancelOrder ? '并作废订单' : ''}`
    await load()
  } catch (e) { notice.value = (e as Error).message }
}

async function doReconcile() {
  try {
    const count = await reconcileOrderLocks()
    notice.value = `对账修复 ${count} 条异常锁库`
    await load()
  } catch (e) { notice.value = (e as Error).message }
}

async function doExpireNow() {
  try {
    const count = await expireOrderLocksNow()
    notice.value = `已释放 ${count} 条到期锁库`
    await load()
  } catch (e) { notice.value = (e as Error).message }
}

onMounted(load)
</script>

<template>
  <div class="space-y-4">
    <div class="flex items-center justify-between flex-wrap gap-2">
      <p class="text-[12px] text-muted-foreground">口径：可售 = 账面 − 锁定 − 在途；释放只减锁定，下推兑现才扣账面</p>
      <div v-if="perms.hasPerm('oms:inventory:manage')" class="flex gap-2">
        <button class="h-8 px-3 border border-border rounded bg-card text-[12px] cursor-pointer flex items-center gap-1.5 hover:border-primary/40" @click="doReconcile"><ShieldAlert :size="13" /> 作废/异常对账</button>
        <button class="h-8 px-3 border border-border rounded bg-card text-[12px] cursor-pointer flex items-center gap-1.5 hover:border-primary/40" @click="doExpireNow"><Clock :size="13" /> 立即扫描到期</button>
        <button class="h-8 px-3 border border-border rounded bg-card text-[12px] cursor-pointer flex items-center gap-1.5 hover:border-primary/40" @click="load"><RefreshCw :size="13" /> 刷新</button>
      </div>
    </div>
    <p v-if="notice" class="text-[12px] text-primary">{{ notice }}</p>

    <!-- KPI 条 -->
    <div class="grid grid-cols-5 gap-3">
      <div v-for="k in kpis" :key="k.label" class="bg-card border border-border rounded-[var(--radius-lg)] p-3">
        <div class="text-[11px] text-muted-foreground">{{ k.label }}</div>
        <div class="text-[20px] font-semibold font-mono-tnum mt-1" :class="k.tone">{{ k.value }}</div>
      </div>
    </div>

    <!-- 报表：SKU 占用 Top + 释放原因分布 -->
    <div class="grid grid-cols-2 gap-3">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 space-y-2">
        <p class="text-[12px] font-medium text-foreground">SKU 锁库占用 Top 10</p>
        <div v-for="s in summary?.topSkus ?? []" :key="s.skuCode" class="space-y-1">
          <div class="flex justify-between text-[11px] text-muted-foreground">
            <span class="font-mono-tnum truncate">{{ s.skuCode }}</span>
            <span>{{ s.quantity }} 件 · {{ s.warehouseCount }} 仓</span>
          </div>
          <div class="h-1.5 rounded bg-muted overflow-hidden">
            <div class="h-full bg-primary" :style="{ width: `${(s.quantity / maxTopQty) * 100}%` }"></div>
          </div>
        </div>
        <p v-if="!summary?.topSkus?.length" class="text-[11px] text-muted-foreground">暂无锁库占用</p>
      </div>
      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 space-y-2">
        <p class="text-[12px] font-medium text-foreground">释放 / 转移原因分布</p>
        <div v-for="[reason, qty] in reasons" :key="reason" class="space-y-1">
          <div class="flex justify-between text-[11px] text-muted-foreground">
            <span>{{ reasonLabel[reason] || reason }}</span><span class="font-mono-tnum">{{ qty }} 件</span>
          </div>
          <div class="h-1.5 rounded bg-muted overflow-hidden">
            <div class="h-full bg-[var(--info)]" :style="{ width: `${(qty / maxReasonQty) * 100}%` }"></div>
          </div>
        </div>
        <p v-if="!reasons.length" class="text-[11px] text-muted-foreground">暂无释放记录</p>
        <div class="pt-2 border-t border-border text-[11px] text-muted-foreground flex gap-4">
          <span>累计兑现 {{ summary?.consumedQty ?? 0 }} 件</span>
          <span>累计释放 {{ summary?.releasedQty ?? 0 }} 件</span>
        </div>
      </div>
    </div>

    <CustomFilterBar :filter="filter" :fields="LOCK_FIELDS" :count-matches="filter.countMatches" />

    <!-- 台账 -->
    <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
      <table class="w-full text-[12px]">
        <thead class="bg-muted text-muted-foreground"><tr>
          <th class="text-left px-3 py-2.5 font-medium">订单号</th>
          <th class="text-left px-3 py-2.5 font-medium">SKU / 商品</th>
          <th class="text-left px-3 py-2.5 font-medium">仓库</th>
          <th class="text-right px-3 py-2.5 font-medium">锁定件数</th>
          <th class="text-left px-3 py-2.5 font-medium">凭证状态</th>
          <th class="text-left px-3 py-2.5 font-medium">释放时间</th>
          <th class="text-left px-3 py-2.5 font-medium">归属公司 / 销售</th>
          <th class="text-left px-3 py-2.5 font-medium">拆合单分组</th>
          <th class="text-right px-3 py-2.5 font-medium">操作</th>
        </tr></thead>
        <tbody>
          <tr v-if="loading"><td colspan="9" class="text-center py-8 text-muted-foreground">加载中…</td></tr>
          <tr v-else-if="!filteredRows.length"><td colspan="9" class="text-center py-8 text-muted-foreground">暂无锁库凭证</td></tr>
          <tr v-for="l in filteredRows" :key="l.lockId" class="border-t border-border hover:bg-[var(--subtle)]">
            <td class="px-3 py-2 font-mono-tnum">{{ l.orderNo }}<span class="ml-1 text-[10px] text-muted-foreground">({{ l.orderStatus }})</span></td>
            <td class="px-3 py-2"><div class="font-mono-tnum">{{ l.channelSkuCode }}</div><div class="text-[11px] text-muted-foreground">{{ l.productName }}</div></td>
            <td class="px-3 py-2">{{ l.warehouseCode }}</td>
            <td class="px-3 py-2 text-right font-mono-tnum">{{ l.quantity }}</td>
            <td class="px-3 py-2">
              {{ statusLabel[l.status] || l.status }}
              <span v-if="l.releaseReason" class="text-[10px] text-muted-foreground">({{ reasonLabel[l.releaseReason] || l.releaseReason }})</span>
            </td>
            <td class="px-3 py-2 font-mono-tnum" :class="releaseTime(l).tone">{{ releaseTime(l).text }}</td>
            <td class="px-3 py-2 text-muted-foreground">{{ l.ownerCompany || '未知公司' }}<span v-if="l.salesName"> · {{ l.salesName }}</span></td>
            <td class="px-3 py-2 font-mono-tnum text-muted-foreground">{{ l.groupNo || '—' }}</td>
            <td class="px-3 py-2 text-right">
              <div class="flex justify-end gap-1">
                <button title="事件流水" class="p-1 rounded text-muted-foreground hover:text-foreground hover:bg-muted cursor-pointer border-0 bg-transparent" @click="openEvents(l)"><History :size="13" /></button>
                <button v-if="l.status === 'held' && perms.hasPerm('oms:inventory:manage')" title="延长 30 分钟" class="p-1 rounded text-muted-foreground hover:text-primary hover:bg-muted cursor-pointer border-0 bg-transparent" @click="doRenew(l)"><Clock :size="13" /></button>
                <button v-if="l.status === 'held' && perms.hasPerm('oms:inventory:manage')" title="释放锁库（并作废订单）" class="p-1 rounded text-muted-foreground hover:text-danger hover:bg-muted cursor-pointer border-0 bg-transparent" @click="doRelease(l, true)"><Unlock :size="13" /></button>
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>

    <Modal :open="eventOpen" :title="eventTitle" width="max-w-[680px]" @close="eventOpen = false">
      <div class="space-y-2 max-h-[60vh] overflow-auto">
        <div v-for="e in eventRows" :key="e.eventId" class="border border-border rounded p-2 text-[11px]">
          <div class="flex justify-between text-muted-foreground">
            <span>{{ e.action }} · {{ e.fromStatus || '—' }} → {{ e.toStatus }} · {{ e.quantity }} 件 · {{ e.operatorName || 'system' }}</span>
            <span>{{ e.createdAt?.slice(0, 19) }}</span>
          </div>
          <div v-if="e.reason || e.sourceOperationId" class="text-muted-foreground mt-0.5">
            {{ e.reason }}{{ e.sourceOperationId ? ` · 操作 ${e.sourceOperationId}` : '' }}
          </div>
        </div>
        <p v-if="!eventLoading && !eventRows.length" class="text-[12px] text-muted-foreground">暂无事件流水</p>
      </div>
      <template #footer>
        <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="eventOpen = false">关闭</button>
      </template>
    </Modal>
  </div>
</template>
