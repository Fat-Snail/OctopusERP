<script setup lang="ts">
import { ref, onMounted, computed } from 'vue'
import { Receipt, Wallet } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'
import { AR_INVOICE_FIELDS, AP_INVOICE_FIELDS } from '@/lib/finFilterFields'
import StatusBadge from '@/components/ui/StatusBadge.vue'
import Modal from '@/components/ui/Modal.vue'
import { getArList, getApList, registerReceipt, registerPayment, getArAging, getApAging, getApPaymentPlan, type ArInvoice, type ApInvoice, type AgingReport, type PaymentPlanReport } from '@/api'
import { useFinPermsStore } from '@/store/modules/finPerms'

const perms = useFinPermsStore()

const tab = ref<'ar' | 'ap' | 'aging'>('ar')
const arRows = ref<ArInvoice[]>([])
const apRows = ref<ApInvoice[]>([])

const { filteredRows: filteredArRows, ...arFilter } = useLocalCustomFilter({ rows: arRows, fields: AR_INVOICE_FIELDS, pageKey: 'fin-ar', tabPath: '/ar-ap' })
const { filteredRows: filteredApRows, ...apFilter } = useLocalCustomFilter({ rows: apRows, fields: AP_INVOICE_FIELDS, pageKey: 'fin-ap', tabPath: '/ar-ap' })
const loading = ref(false)
const settleOpen = ref(false)
const settleTarget = ref<ArInvoice | ApInvoice | null>(null)
const settleForm = ref({ amount: 0, paymentMethod: '银行转账', bankReference: '' })
const error = ref('')

// 账龄分析（口径统一在后端，前端只展示）
const agingSide = ref<'ar' | 'ap'>('ar')
const arAging = ref<AgingReport | null>(null)
const apAging = ref<AgingReport | null>(null)
const paymentPlan = ref<PaymentPlanReport | null>(null)
const agingLoading = ref(false)
const currentAging = computed(() => agingSide.value === 'ar' ? arAging.value : apAging.value)

async function loadAging() {
  agingLoading.value = true
  try {
    const [ar, ap, plan] = await Promise.all([
      getArAging().catch(() => null),
      getApAging().catch(() => null),
      getApPaymentPlan().catch(() => null),
    ])
    arAging.value = ar
    apAging.value = ap
    paymentPlan.value = plan
  } finally { agingLoading.value = false }
}

const statusLabels: Record<string, string> = { open: '未结清', partial: '部分结清', settled: '已结清', closed: '已关闭' }
const outstandingAr = computed(() => arRows.value.reduce((s, r) => s + (r.amount - r.receivedAmount), 0))
const outstandingAp = computed(() => apRows.value.reduce((s, r) => s + (r.amount - r.paidAmount), 0))

async function load() {
  loading.value = true
  try {
    const [ar, ap] = await Promise.all([getArList().catch(() => []), getApList().catch(() => [])])
    arRows.value = ar
    apRows.value = ap
  } finally { loading.value = false }
}

function openSettle(row: ArInvoice | ApInvoice) {
  const remaining = tab.value === 'ar' ? row.amount - (row as ArInvoice).receivedAmount : row.amount - (row as ApInvoice).paidAmount
  settleTarget.value = row
  settleForm.value = { amount: Number(remaining.toFixed(2)), paymentMethod: '银行转账', bankReference: '' }
  error.value = ''
  settleOpen.value = true
}

async function submitSettle() {
  if (!settleTarget.value || settleForm.value.amount <= 0) { error.value = '金额必须大于 0'; return }
  try {
    if (tab.value === 'ar') await registerReceipt(settleTarget.value.invoiceId, settleForm.value)
    else await registerPayment(settleTarget.value.invoiceId, settleForm.value)
    settleOpen.value = false
    await load()
  } catch (e) { error.value = (e as Error).message }
}

function fmt(v: number) { return Number(v ?? 0).toLocaleString('zh-CN', { minimumFractionDigits: 2 }) }
onMounted(() => { load(); loadAging() })
</script>

<template>
  <div>
    <PageHeader title="应收应付" sub="客户应收与供应商应付的发票及收付款登记">
      <template #tabs>
        <div class="flex gap-1 -mb-px">
          <button :class="['px-4 py-2 text-[12px] border-b-2 cursor-pointer', tab === 'ar' ? 'border-primary text-primary font-medium' : 'border-transparent text-muted-foreground']" @click="tab = 'ar'">应收账款</button>
          <button :class="['px-4 py-2 text-[12px] border-b-2 cursor-pointer', tab === 'ap' ? 'border-primary text-primary font-medium' : 'border-transparent text-muted-foreground']" @click="tab = 'ap'">应付账款</button>
          <button :class="['px-4 py-2 text-[12px] border-b-2 cursor-pointer', tab === 'aging' ? 'border-primary text-primary font-medium' : 'border-transparent text-muted-foreground']" @click="tab = 'aging'">账龄分析</button>
        </div>
      </template>
    </PageHeader>
    <div v-if="tab === 'aging'" class="p-5 space-y-4">
      <div class="flex items-center gap-3">
        <div class="flex gap-1 border border-border rounded p-0.5">
          <button :class="['px-3 py-1 text-[12px] rounded cursor-pointer', agingSide === 'ar' ? 'bg-primary text-primary-foreground' : 'text-muted-foreground']" @click="agingSide = 'ar'">应收账龄</button>
          <button :class="['px-3 py-1 text-[12px] rounded cursor-pointer', agingSide === 'ap' ? 'bg-primary text-primary-foreground' : 'text-muted-foreground']" @click="agingSide = 'ap'">应付账龄</button>
        </div>
        <span v-if="currentAging" class="text-[11px] text-muted-foreground">基准日 {{ currentAging.asOf?.slice(0, 10) }} · {{ currentAging.invoiceCount }} 张未结清发票</span>
      </div>

      <div v-if="loading || agingLoading" class="text-[12px] text-muted-foreground py-8 text-center">加载中...</div>
      <template v-else-if="currentAging">
        <div class="grid grid-cols-2 gap-4">
          <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
            <div class="text-[12px] text-muted-foreground">{{ agingSide === 'ar' ? '应收未结余额' : '应付未结余额' }}</div>
            <div class="text-[22px] font-semibold font-mono-tnum text-foreground mt-1">¥ {{ fmt(currentAging.totalOutstanding) }}</div>
          </div>
          <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
            <div class="text-[12px] text-muted-foreground">其中已逾期（{{ currentAging.overdueCount }} 张）</div>
            <div class="text-[22px] font-semibold font-mono-tnum text-danger mt-1">¥ {{ fmt(currentAging.overdueAmount) }}</div>
          </div>
        </div>

        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div class="px-4 py-2.5 text-[12px] font-medium border-b border-border">账龄分桶</div>
          <table class="w-full text-[12px]">
            <thead class="bg-muted text-muted-foreground"><tr>
              <th class="text-left px-4 py-2 font-medium">账龄区间</th>
              <th class="text-right px-4 py-2 font-medium">发票数</th>
              <th class="text-right px-4 py-2 font-medium">未结金额</th>
              <th class="text-left px-4 py-2 font-medium">占比</th>
            </tr></thead>
            <tbody>
              <tr v-for="b in currentAging.buckets" :key="b.label" class="border-t border-border">
                <td class="px-4 py-2">{{ b.label }}</td>
                <td class="px-4 py-2 text-right font-mono-tnum">{{ b.count }}</td>
                <td class="px-4 py-2 text-right font-mono-tnum">{{ fmt(b.amount) }}</td>
                <td class="px-4 py-2 text-muted-foreground">
                  <div class="w-24 h-1.5 bg-muted rounded-full overflow-hidden">
                    <div class="h-full bg-primary" :style="{ width: (currentAging.totalOutstanding > 0 ? (b.amount / currentAging.totalOutstanding * 100) : 0) + '%' }" />
                  </div>
                </td>
              </tr>
            </tbody>
          </table>
        </div>

        <div v-if="agingSide === 'ap' && paymentPlan" class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div class="px-4 py-2.5 text-[12px] font-medium border-b border-border">付款计划 · 合计 ¥ {{ fmt(paymentPlan.totalPlanned) }}</div>
          <table class="w-full text-[12px]">
            <thead class="bg-muted text-muted-foreground"><tr>
              <th class="text-left px-4 py-2 font-medium">到期区间</th>
              <th class="text-right px-4 py-2 font-medium">笔数</th>
              <th class="text-right px-4 py-2 font-medium">金额</th>
            </tr></thead>
            <tbody>
              <tr v-for="b in paymentPlan.buckets" :key="b.label" class="border-t border-border">
                <td class="px-4 py-2">{{ b.label }}</td>
                <td class="px-4 py-2 text-right font-mono-tnum">{{ b.count }}</td>
                <td class="px-4 py-2 text-right font-mono-tnum">{{ fmt(b.amount) }}</td>
              </tr>
            </tbody>
          </table>
        </div>

        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div class="px-4 py-2.5 text-[12px] font-medium border-b border-border">未结清明细</div>
          <table class="w-full text-[12px]">
            <thead class="bg-muted text-muted-foreground"><tr>
              <th class="text-left px-4 py-2 font-medium">发票号</th>
              <th class="text-left px-4 py-2 font-medium">{{ agingSide === 'ar' ? '客户' : '供应商' }}</th>
              <th class="text-right px-4 py-2 font-medium">未结金额</th>
              <th class="text-right px-4 py-2 font-medium">账龄</th>
              <th class="text-left px-4 py-2 font-medium">分桶</th>
            </tr></thead>
            <tbody>
              <tr v-for="r in currentAging.items" :key="r.invoiceId" class="border-t border-border">
                <td class="px-4 py-2 font-mono-tnum">{{ r.invoiceNo }}</td>
                <td class="px-4 py-2">{{ r.counterparty }}</td>
                <td class="px-4 py-2 text-right font-mono-tnum">{{ fmt(r.outstanding) }}</td>
                <td class="px-4 py-2 text-right font-mono-tnum">{{ r.agingDays }} 天</td>
                <td class="px-4 py-2">{{ r.bucket }}<span v-if="r.isOverdue" class="ml-1 text-danger">· 逾期</span></td>
              </tr>
              <tr v-if="currentAging.items.length === 0"><td colspan="5" class="text-center py-6 text-muted-foreground">暂无未结清发票</td></tr>
            </tbody>
          </table>
        </div>
      </template>
      <div v-else class="text-[12px] text-muted-foreground py-8 text-center">暂无账龄数据</div>
    </div>
    <div v-else class="p-5 space-y-3">
      <div class="space-y-2">
        <CustomFilterBar v-if="tab === 'ar'" :filter="arFilter" :fields="AR_INVOICE_FIELDS" :count-matches="arFilter.countMatches" />
        <CustomFilterBar v-if="tab === 'ap'" :filter="apFilter" :fields="AP_INVOICE_FIELDS" :count-matches="apFilter.countMatches" />
      </div>
      <div class="grid grid-cols-2 gap-4 mb-4">
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <div class="text-[12px] text-muted-foreground">应收未结余额</div>
          <div class="text-[22px] font-semibold font-mono-tnum text-foreground mt-1">¥ {{ fmt(outstandingAr) }}</div>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
          <div class="text-[12px] text-muted-foreground">应付未结余额</div>
          <div class="text-[22px] font-semibold font-mono-tnum text-foreground mt-1">¥ {{ fmt(outstandingAp) }}</div>
        </div>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <table class="w-full text-[12px]">
          <thead class="bg-muted text-muted-foreground"><tr>
            <th class="text-left px-4 py-2.5 font-medium">发票号</th>
            <th class="text-left px-4 py-2.5 font-medium">{{ tab === 'ar' ? '客户' : '供应商' }}</th>
            <th class="text-right px-4 py-2.5 font-medium">金额</th>
            <th class="text-right px-4 py-2.5 font-medium">{{ tab === 'ar' ? '已收' : '已付' }}</th>
            <th class="text-right px-4 py-2.5 font-medium">未结</th>
            <th class="text-left px-4 py-2.5 font-medium">开票日期</th>
            <th class="text-left px-4 py-2.5 font-medium">状态</th>
            <th class="text-right px-4 py-2.5 font-medium">操作</th>
          </tr></thead>
          <tbody>
            <template v-if="tab === 'ar'">
              <tr v-for="r in filteredArRows" :key="r.invoiceId" class="border-t border-border hover:bg-[var(--subtle)]">
                <td class="px-4 py-2.5 font-mono-tnum">{{ r.invoiceNo }}</td>
                <td class="px-4 py-2.5">{{ r.customerName }}</td>
                <td class="px-4 py-2.5 text-right font-mono-tnum">{{ fmt(r.amount) }}</td>
                <td class="px-4 py-2.5 text-right font-mono-tnum">{{ fmt(r.receivedAmount) }}</td>
                <td class="px-4 py-2.5 text-right font-mono-tnum">{{ fmt(r.amount - r.receivedAmount) }}</td>
                <td class="px-4 py-2.5 text-muted-foreground">{{ r.invoiceDate?.slice(0, 10) }}</td>
                <td class="px-4 py-2.5"><StatusBadge :value="r.status" :labels="statusLabels" /></td>
                <td class="px-4 py-2.5 text-right"><button v-if="r.status !== 'settled' && r.status !== 'closed' && perms.hasPerm('fin:ar:receipt')" class="inline-flex items-center gap-1 px-2 py-1 text-[11px] border border-border rounded bg-card cursor-pointer" @click="openSettle(r)"><Receipt :size="12" /> 登记收款</button><span v-else class="text-muted-foreground">—</span></td>
              </tr>
            </template>
            <template v-else>
              <tr v-for="r in filteredApRows" :key="r.invoiceId" class="border-t border-border hover:bg-[var(--subtle)]">
                <td class="px-4 py-2.5 font-mono-tnum">{{ r.invoiceNo }}</td>
                <td class="px-4 py-2.5">{{ r.supplierName }}</td>
                <td class="px-4 py-2.5 text-right font-mono-tnum">{{ fmt(r.amount) }}</td>
                <td class="px-4 py-2.5 text-right font-mono-tnum">{{ fmt(r.paidAmount) }}</td>
                <td class="px-4 py-2.5 text-right font-mono-tnum">{{ fmt(r.amount - r.paidAmount) }}</td>
                <td class="px-4 py-2.5 text-muted-foreground">{{ r.invoiceDate?.slice(0, 10) }}</td>
                <td class="px-4 py-2.5"><StatusBadge :value="r.status" :labels="statusLabels" /></td>
                <td class="px-4 py-2.5 text-right"><button v-if="r.status !== 'settled' && r.status !== 'closed' && perms.hasPerm('fin:ap:payment')" class="inline-flex items-center gap-1 px-2 py-1 text-[11px] border border-border rounded bg-card cursor-pointer" @click="openSettle(r)"><Wallet :size="12" /> 登记付款</button><span v-else class="text-muted-foreground">—</span></td>
              </tr>
            </template>
            <tr v-if="loading || (tab === 'ar' ? filteredArRows.length === 0 : filteredApRows.length === 0)"><td colspan="8" class="text-center py-8 text-muted-foreground">{{ loading ? '加载中...' : '暂无数据' }}</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <Modal :open="settleOpen" :title="tab === 'ar' ? '登记收款' : '登记付款'" @close="settleOpen = false">
      <div v-if="settleTarget" class="space-y-3">
        <div class="text-[12px] p-2 bg-muted rounded">{{ settleTarget.invoiceNo }} · 金额 {{ fmt(settleTarget.amount) }}</div>
        <label class="block text-[12px]">金额<input v-model.number="settleForm.amount" type="number" min="0" step="0.01" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
        <label class="block text-[12px]">收付方式<input v-model="settleForm.paymentMethod" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
        <label class="block text-[12px]">银行流水号<input v-model="settleForm.bankReference" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
        <p v-if="error" class="text-[12px] text-danger">{{ error }}</p>
      </div>
      <template #footer>
        <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="settleOpen = false">取消</button>
        <button class="px-3 py-1.5 bg-primary text-primary-foreground rounded text-[12px] cursor-pointer border-0" @click="submitSettle">确认登记</button>
      </template>
    </Modal>
  </div>
</template>
