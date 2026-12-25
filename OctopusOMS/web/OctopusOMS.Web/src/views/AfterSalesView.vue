<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { Plus, CheckCircle, CircleCheck, XCircle, Play, Ban, Eye, History } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'
import { AFTER_SALE_FIELDS } from '@/lib/omsFilterFields'
import StatusBadge from '@/components/ui/StatusBadge.vue'
import UserBadge from '@/components/app/UserBadge.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'
import Modal from '@/components/ui/Modal.vue'
import { useOmsPermsStore } from '@/store/modules/omsPerms'

// 售后审批（批准/驳回）会直接触发退款与财务凭证，单独一档 oms:refund:approve；
// 其余流转（发起/处理/取消/完成）是 oms:aftersale:manage。
const perms = useOmsPermsStore()
import {
  getAfterSales, getAfterSale, getAfterSaleAudit, createAfterSale, approveAfterSale,
  rejectAfterSale, processAfterSale, cancelAfterSale, completeAfterSale,
  type AfterSale, type AfterSaleAudit,
} from '@/api'

const rows = ref<AfterSale[]>([])

const { filteredRows, ...filter } = useLocalCustomFilter({ rows, fields: AFTER_SALE_FIELDS, pageKey: 'oms-after-sales', tabPath: '/after-sales' })
const loading = ref(false)
const statusFilter = ref('')
const typeFilter = ref('')
const open = ref(false)
const error = ref('')
const notice = ref('')
const form = ref({ orderId: 0, type: 'refund', amount: 0, reason: '', note: '' })
const detail = ref<AfterSale | null>(null)
const detailOpen = ref(false)
const audits = ref<AfterSaleAudit[]>([])
const auditOpen = ref(false)

// V2 P2：售后明细点击商品名 → PLM 详情抽屉
const productDrawerOpen = ref(false)
const productDrawerId = ref<number | null>(null)
const productDrawerTitle = ref('')

function openProduct(id: number | null | undefined, name?: string) {
  if (!id) return
  productDrawerId.value = id
  productDrawerTitle.value = name ?? ''
  productDrawerOpen.value = true
}

const statusLabels: Record<string, string> = {
  pending: '待审批', approved: '已批准', processing: '处理中',
  completed: '已完成', rejected: '已驳回', cancelled: '已取消',
}
const typeLabels: Record<string, string> = { refund: '退款', return: '退货', exchange: '换货', supplement: '补发' }

async function load() {
  loading.value = true
  try { rows.value = await getAfterSales(statusFilter.value || undefined, typeFilter.value || undefined) }
  catch { rows.value = [] } finally { loading.value = false }
}

async function submit() {
  error.value = ''
  if ((form.value.type === 'refund' || form.value.type === 'return') && form.value.amount <= 0) {
    error.value = '退款/退货金额必须 > 0'; return
  }
  if (form.value.type === 'supplement' && form.value.amount !== 0) {
    error.value = '补发金额必须为 0'; return
  }
  try {
    await createAfterSale(form.value)
    open.value = false
    form.value = { orderId: 0, type: 'refund', amount: 0, reason: '', note: '' }
    await load()
  } catch (e) { error.value = (e as Error).message }
}

async function act(fn: () => Promise<unknown>, msg: string) {
  notice.value = ''
  try { await fn(); notice.value = msg; await load() } catch (e) { error.value = (e as Error).message }
}

async function doApprove(r: AfterSale) { await act(() => approveAfterSale(r.afterSaleId, ''), '已批准') }
async function doReject(r: AfterSale) {
  const note = window.prompt('驳回原因', '不符合售后政策') ?? ''
  await act(() => rejectAfterSale(r.afterSaleId, note), '已驳回')
}
async function doProcess(r: AfterSale) { await act(() => processAfterSale(r.afterSaleId, '开始处理'), '已开始处理') }
async function doCancel(r: AfterSale) {
  if (!window.confirm('确认取消该售后单？')) return
  await act(() => cancelAfterSale(r.afterSaleId, '运营取消'), '已取消')
}
async function doComplete(r: AfterSale) {
  const voucher = window.prompt('财务凭证号（可留空）', '') ?? ''
  await act(() => completeAfterSale(r.afterSaleId, voucher || undefined), '已完成')
}

async function openDetail(r: AfterSale) {
  detail.value = await getAfterSale(r.afterSaleId)
  detailOpen.value = true
}
async function openAudit(r: AfterSale) {
  audits.value = await getAfterSaleAudit(r.afterSaleId)
  auditOpen.value = true
}
function fmt(v: number) { return Number(v ?? 0).toLocaleString('zh-CN', { minimumFractionDigits: 2 }) }
onMounted(load)
</script>

<template>
  <div>
    <PageHeader title="售后管理" sub="退款 / 退货 / 换货 / 补发的完整状态机与订单、库存、财务联动">
      <template #actions>
        <button v-if="perms.hasPerm('oms:aftersale:manage')" class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium border-0 cursor-pointer" @click="open = true"><Plus :size="14" /> 发起售后</button>
      </template>
    </PageHeader>
    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="filter" :fields="AFTER_SALE_FIELDS" :count-matches="filter.countMatches" />
      <p v-if="error" class="text-[12px] text-danger">{{ error }}</p>
      <p v-if="notice" class="text-[12px] text-primary">{{ notice }}</p>
      <div class="flex items-center gap-3">
        <select v-model="statusFilter" class="h-8 px-2 border border-border rounded bg-card text-[12px]" @change="load">
          <option value="">全部状态</option>
          <option v-for="(v, k) in statusLabels" :key="k" :value="k">{{ v }}</option>
        </select>
        <select v-model="typeFilter" class="h-8 px-2 border border-border rounded bg-card text-[12px]" @change="load">
          <option value="">全部类型</option>
          <option v-for="(v, k) in typeLabels" :key="k" :value="k">{{ v }}</option>
        </select>
        <span class="ml-auto text-[11px] text-muted-foreground">共 {{ filteredRows.length }} 条</span>
      </div>
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <table class="w-full text-[12px]">
          <thead class="bg-muted text-muted-foreground"><tr>
            <th class="text-left px-4 py-2.5 font-medium">售后单号</th><th class="text-left px-4 py-2.5 font-medium">订单 ID</th>
            <th class="text-left px-4 py-2.5 font-medium">类型</th><th class="text-right px-4 py-2.5 font-medium">金额</th>
            <th class="text-left px-4 py-2.5 font-medium">原因</th><th class="text-left px-4 py-2.5 font-medium">状态</th>
            <th class="text-left px-4 py-2.5 font-medium">创建人</th>
            <th class="text-left px-4 py-2.5 font-medium">凭证/WMS</th>
            <th class="text-right px-4 py-2.5 font-medium">操作</th>
          </tr></thead>
          <tbody>
            <tr v-if="loading"><td colspan="9" class="text-center py-8 text-muted-foreground">加载中...</td></tr>
            <tr v-else-if="filteredRows.length === 0"><td colspan="9" class="text-center py-8 text-muted-foreground">暂无售后单</td></tr>
            <tr v-for="r in filteredRows" :key="r.afterSaleId" class="border-t border-border hover:bg-[var(--subtle)]">
              <td class="px-4 py-2.5 font-mono-tnum">{{ r.afterSaleNo }}</td><td class="px-4 py-2.5 font-mono-tnum">{{ r.orderId }}</td>
              <td class="px-4 py-2.5">{{ typeLabels[r.afterSaleType] ?? r.afterSaleType }}</td>
              <td class="px-4 py-2.5 text-right font-mono-tnum">{{ fmt(r.amount) }}</td>
              <td class="px-4 py-2.5 max-w-[180px] truncate text-muted-foreground">{{ r.reason || '—' }}</td>
              <td class="px-4 py-2.5"><StatusBadge :value="r.status" :labels="statusLabels" /></td>
              <td class="px-4 py-2.5"><UserBadge :display="r.createdByDisplay" :name="r.createdByName" :dept="r.createdByDept" /></td>
              <td class="px-4 py-2.5 text-muted-foreground max-w-[140px] truncate">{{ r.financeVoucherNo || (r.wmsOutboundOrderId ? `WMS#${r.wmsOutboundOrderId}` : '—') }}</td>
              <td class="px-4 py-2.5">
                <div class="flex items-center justify-end gap-1 whitespace-nowrap">
                  <button v-if="r.status === 'pending' && perms.hasPerm('oms:refund:approve')" class="inline-flex items-center gap-1 px-2 py-1 text-[11px] border border-border rounded bg-card cursor-pointer" @click="doApprove(r)"><CheckCircle :size="12" /> 批准</button>
                  <button v-if="r.status === 'pending' && perms.hasPerm('oms:refund:approve')" class="px-2 py-1 text-[11px] border border-border rounded bg-card cursor-pointer" @click="doReject(r)">驳回</button>
                  <button v-if="r.status === 'approved' && perms.hasPerm('oms:aftersale:manage')" class="inline-flex items-center gap-1 px-2 py-1 text-[11px] border border-border rounded bg-card cursor-pointer" @click="doProcess(r)"><Play :size="12" /> 处理</button>
                  <button v-if="r.status === 'approved' && perms.hasPerm('oms:aftersale:manage')" class="px-2 py-1 text-[11px] border border-border rounded bg-card cursor-pointer" @click="doCancel(r)">取消</button>
                  <button v-if="r.status === 'processing' && perms.hasPerm('oms:aftersale:manage')" class="inline-flex items-center gap-1 px-2 py-1 text-[11px] bg-primary text-primary-foreground rounded border-0 cursor-pointer" @click="doComplete(r)"><CircleCheck :size="12" /> 完成</button>
                  <button class="p-1 border-0 bg-transparent text-muted-foreground hover:text-foreground cursor-pointer" title="详情" @click="openDetail(r)"><Eye :size="13" /></button>
                  <button class="p-1 border-0 bg-transparent text-muted-foreground hover:text-foreground cursor-pointer" title="审计" @click="openAudit(r)"><History :size="13" /></button>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <Modal :open="open" title="发起售后" @close="open = false">
      <div class="space-y-3">
        <div class="grid grid-cols-2 gap-3">
          <label class="block text-[12px]">订单 ID<input v-model.number="form.orderId" type="number" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
          <label class="block text-[12px]">售后类型<select v-model="form.type" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card"><option v-for="(v, k) in typeLabels" :key="k" :value="k">{{ v }}</option></select></label>
        </div>
        <label class="block text-[12px]">金额<input v-model.number="form.amount" type="number" min="0" step="0.01" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
        <label class="block text-[12px]">原因<input v-model="form.reason" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
        <label class="block text-[12px]">备注<input v-model="form.note" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
        <p class="text-[11px] text-muted-foreground">退款/退货金额须大于 0 且不超过已付款；换货/补发金额为 0</p>
        <p v-if="error" class="text-[12px] text-danger">{{ error }}</p>
      </div>
      <template #footer>
        <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="open = false">取消</button>
        <button class="px-3 py-1.5 bg-primary text-primary-foreground rounded text-[12px] cursor-pointer border-0" @click="submit">提交</button>
      </template>
    </Modal>

    <Modal :open="detailOpen" title="售后详情" @close="detailOpen = false">
      <div v-if="detail" class="space-y-3 text-[12px]">
        <div class="grid grid-cols-2 gap-2">
          <div><span class="text-muted-foreground">售后单号：</span>{{ detail.afterSaleNo }}</div>
          <div><span class="text-muted-foreground">状态：</span>{{ statusLabels[detail.status] ?? detail.status }}</div>
          <div><span class="text-muted-foreground">类型：</span>{{ typeLabels[detail.afterSaleType] ?? detail.afterSaleType }}</div>
          <div><span class="text-muted-foreground">金额：</span>¥ {{ fmt(detail.amount) }}</div>
          <div><span class="text-muted-foreground">财务凭证：</span>{{ detail.financeVoucherNo || '—' }}</div>
          <div><span class="text-muted-foreground">WMS 出库：</span>{{ detail.wmsOutboundOrderId || '—' }}</div>
        </div>
        <div v-if="detail.items && detail.items.length" class="border border-border rounded overflow-hidden">
          <table class="w-full text-[11px]">
            <thead class="bg-muted text-muted-foreground"><tr><th class="text-left px-2 py-1.5">SKU</th><th class="text-left px-2 py-1.5">名称</th><th class="text-right px-2 py-1.5">数量</th><th class="text-right px-2 py-1.5">金额</th></tr></thead>
            <tbody>
              <tr v-for="it in detail.items" :key="it.itemId" class="border-t border-border">
                <td class="px-2 py-1.5 font-mono">{{ it.channelSkuCode }}</td>
                <td class="px-2 py-1.5"><button v-if="it.plmProductId" class="text-left text-primary hover:underline border-0 bg-transparent cursor-pointer p-0" @click="openProduct(it.plmProductId, it.productName)">{{ it.productName }}</button><span v-else>{{ it.productName }}</span></td>
                <td class="px-2 py-1.5 text-right">{{ it.quantity }}</td>
                <td class="px-2 py-1.5 text-right">{{ fmt(it.amount) }}</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
      <template #footer><button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="detailOpen = false">关闭</button></template>
    </Modal>

    <Modal :open="auditOpen" title="售后状态审计" @close="auditOpen = false">
      <div class="space-y-2 max-h-[60vh] overflow-auto">
        <div v-for="a in audits" :key="a.auditId" class="border border-border rounded p-2 text-[11px]">
          <div class="flex justify-between text-muted-foreground"><span>{{ a.fromStatus }} → {{ a.toStatus }} · {{ a.action }} · {{ a.operator }}</span><span>{{ a.createdAt }}</span></div>
          <p v-if="a.note">{{ a.note }}</p>
        </div>
        <p v-if="audits.length === 0" class="text-[12px] text-muted-foreground">暂无审计记录</p>
      </div>
      <template #footer><button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="auditOpen = false">关闭</button></template>
    </Modal>

    <ProductDetailDrawer
      :open="productDrawerOpen"
      :product-id="productDrawerId"
      :title="productDrawerTitle"
      @close="productDrawerOpen = false"
    />
  </div>
</template>
