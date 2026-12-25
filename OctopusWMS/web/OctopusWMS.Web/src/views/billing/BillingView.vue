<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { useWmsPermsStore } from '@/store/modules/wmsPerms'
import { ReceiptText, ListChecks, FileSpreadsheet } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getRules, getChargeEvents, getBills, calcStorage, generateBill, postBill } from '@/api/billing'
import type { BillingRule, ChargeEvent, BillingBill } from '@/api/billing/types'
import { FEE_TYPE_LABEL } from '@/api/billing/types'

// 仓租计算/账单生成/账单过账都会产生财务事实（wms:billing:manage），仅 admin。
const perms = useWmsPermsStore()

const tab = ref<'rules' | 'events' | 'bills'>('rules')
const rules = ref<BillingRule[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rules, pageKey: 'wms-billing-billingview', tabPath: '/billing' })
const events = ref<ChargeEvent[]>([])
const bills = ref<BillingBill[]>([])
const loading = ref(false)
const errorMsg = ref('')
const from = ref(new Date(Date.now() - 30 * 86400000).toISOString().slice(0, 10))
const to = ref(new Date().toISOString().slice(0, 10))
const billNo = ref('')

async function loadAll() {
  loading.value = true
  errorMsg.value = ''
  try {
    const [r, e, b] = await Promise.all([getRules(), getChargeEvents(), getBills()])
    rules.value = r.rows; events.value = e.rows; bills.value = b.rows
  } catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(loadAll)

async function doCalcStorage() {
  try { await calcStorage(from.value, to.value); await loadAll() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '计费失败' }
}
async function doGenerate() {
  try { await generateBill(billNo.value || `BILL-${Date.now()}`, from.value, to.value); await loadAll() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '出账失败' }
}
async function doPost(b: BillingBill) {
  const no = window.prompt('请输入 FIN 中已过账的凭证号（需先创建并过账）', '')
  if (!no) return
  try { await postBill(b.billId, no); await loadAll() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '过账失败' }
}
function switchTab(t: 'rules' | 'events' | 'bills') { tab.value = t }
</script>

<template>
  <div>
    <PageHeader title="仓储计费引擎" sub="仓租 / 操作费 / 贴标 / 头程 / 关税代垫 / 尾程，按货主出账">
      <template #actions>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="loadAll">刷新</button>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>

    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>

      <div class="flex gap-2">
        <button v-for="t in (['rules','events','bills'] as const)" :key="t"
          class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border text-[12px] cursor-pointer"
          :class="tab === t ? 'bg-primary text-primary-foreground border-primary' : 'bg-card text-foreground border-border'"
          @click="switchTab(t)">
          {{ t === 'rules' ? '费率规则' : t === 'events' ? '待出账事件' : '货主账单' }}
        </button>
      </div>

      <template v-if="tab === 'rules'">
        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div v-if="loading" class="py-16 text-center text-[13px] text-muted-foreground">加载中...</div>
          <table v-else class="w-full border-collapse">
            <thead><tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">规则</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">费用类型</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">计费基准</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">单价</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">币种</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">货主</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">状态</th>
            </tr></thead>
            <tbody>
              <tr v-for="r in filteredRows" :key="r.ruleId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
                <td class="px-3 py-2.5 text-[12px] text-foreground">{{ r.ruleName }}</td>
                <td class="px-3 py-2.5 text-[12px] text-foreground">{{ FEE_TYPE_LABEL[r.feeType] || r.feeType }}</td>
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ r.chargeBasis }}</td>
                <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ r.unitPrice }}</td>
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ r.currencyCode }}</td>
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ r.ownerId ?? '通用' }}</td>
                <td class="px-3 py-2.5 text-[12px]" :class="r.isActive ? 'text-[var(--success)]' : 'text-muted-foreground'">{{ r.isActive ? '启用' : '停用' }}</td>
              </tr>
              <tr v-if="filteredRows.length === 0"><td colspan="7" class="text-center py-12 text-[13px] text-muted-foreground">暂无费率</td></tr>
            </tbody>
          </table>
        </div>
      </template>

      <template v-else-if="tab === 'events'">
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex flex-wrap items-center gap-2">
          <ReceiptText :size="14" class="text-muted-foreground" />
          <input v-model="from" type="date" class="h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
          <span class="text-[12px] text-muted-foreground">至</span>
          <input v-model="to" type="date" class="h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
          <button v-if="perms.hasPerm('wms:billing:manage')" class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="doCalcStorage">计算仓租</button>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <table class="w-full border-collapse">
            <thead><tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">费用类型</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">业务单号</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">数量</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">金额</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">币种</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">出账状态</th>
            </tr></thead>
            <tbody>
              <tr v-for="e in events" :key="e.eventId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
                <td class="px-3 py-2.5 text-[12px] text-foreground">{{ FEE_TYPE_LABEL[e.feeType] || e.feeType }}</td>
                <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ e.refNo }}</td>
                <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-muted-foreground">{{ e.qty }} {{ e.unit }}</td>
                <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ e.amount }}</td>
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ e.currencyCode }}</td>
                <td class="px-3 py-2.5 text-[12px]" :class="e.billedBillId ? 'text-[var(--success)]' : 'text-[var(--warning)]'">{{ e.billedBillId ? '已出账' : '待出账' }}</td>
              </tr>
              <tr v-if="events.length === 0"><td colspan="6" class="text-center py-12 text-[13px] text-muted-foreground">暂无待出账事件</td></tr>
            </tbody>
          </table>
        </div>
      </template>

      <template v-else>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex flex-wrap items-center gap-2">
          <FileSpreadsheet :size="14" class="text-muted-foreground" />
          <input v-model="billNo" type="text" placeholder="账单号（留空自动生成）" class="h-[var(--row-h)] w-56 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
          <input v-model="from" type="date" class="h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
          <input v-model="to" type="date" class="h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
          <button v-if="perms.hasPerm('wms:billing:manage')" class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="doGenerate">生成账单</button>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <table class="w-full border-collapse">
            <thead><tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">账单号</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">期间</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">原币合计</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">本位币合计</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">状态</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">FIN 凭证</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
            </tr></thead>
            <tbody>
              <tr v-for="b in bills" :key="b.billId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
                <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ b.billNo }}</td>
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ b.periodFrom?.slice(0,10) }} ~ {{ b.periodTo?.slice(0,10) }}</td>
                <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ b.totalOriginalAmount }}</td>
                <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ b.totalBaseAmount }}</td>
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ b.status }}</td>
                <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ b.finVoucherNo || '—' }}</td>
                <td class="px-3 py-2.5 text-right">
                  <button v-if="b.status !== 'posted' && perms.hasPerm('wms:billing:manage')" class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="doPost(b)">过账</button>
                  <span v-else-if="b.status === 'posted'" class="text-[12px] text-muted-foreground">已过账</span>
                  <span v-else class="text-[12px] text-muted-foreground">—</span>
                </td>
              </tr>
              <tr v-if="bills.length === 0"><td colspan="7" class="text-center py-12 text-[13px] text-muted-foreground">暂无账单</td></tr>
            </tbody>
          </table>
        </div>
      </template>
    </div>
  </div>
</template>
