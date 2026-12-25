<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { Plus, X } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import ProductDetailDrawer from '@/components/app/ProductDetailDrawer.vue'
import {
  getAsns, createAsn, arriveAsn, generateInbound, receiveAsn, getDiffs, confirmDiff,
} from '@/api/asn'
import type { AsnRow, AsnInput, ReceivingDiff } from '@/api/asn/types'
import { ASN_STATUS, DIFF_TYPE } from '@/api/asn/types'

const rows = ref<AsnRow[]>([])
const total = ref(0)
const statusFilter = ref('')
const loading = ref(false)
const errorMsg = ref('')

const diffs = ref<ReceivingDiff[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: diffs, pageKey: 'wms-asn-asnview', tabPath: '/asn' })
const diffAsnNo = ref('')

const dialogOpen = ref(false)
const createForm = ref<AsnInput>({
  warehouseId: 1, headwayShipmentId: null, stockType: 'duty_paid',
  expectedArrivalAt: new Date().toISOString().slice(0, 16), remark: '',
  items: [{ plmProductId: null, productName: '', productCode: '', expectedQty: 0 }],
})

const receiveRow = ref<AsnRow | null>(null)
const receiveLines = ref<Array<{ itemId: number; receivedQty: number; damageQty: number }>>([])

// V2 P2：ASN 明细里的商品名可直接打开 PLM 商品详情
const drawerOpen = ref(false)
const drawerProductId = ref<number | null>(null)
function openProduct(id: number | null) {
  if (!id) return
  drawerProductId.value = id
  drawerOpen.value = true
}

async function loadData() {
  loading.value = true
  errorMsg.value = ''
  try {
    const result = await getAsns({ status: statusFilter.value || undefined })
    rows.value = result.rows
    total.value = result.total
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
    rows.value = []
  } finally {
    loading.value = false
  }
}

onMounted(loadData)

async function act(fn: () => Promise<unknown>) {
  errorMsg.value = ''
  try { await fn(); await loadData() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '操作失败' }
}

function openCreate() {
  createForm.value = {
    warehouseId: 1, headwayShipmentId: null, stockType: 'duty_paid',
    expectedArrivalAt: new Date().toISOString().slice(0, 16), remark: '',
    items: [{ plmProductId: null, productName: '', productCode: '', expectedQty: 0 }],
  }
  dialogOpen.value = true
}

async function handleCreate() {
  await act(async () => {
    await createAsn(createForm.value)
    dialogOpen.value = false
  })
}

function openReceive(row: AsnRow) {
  receiveRow.value = row
  receiveLines.value = row.items.map(i => ({ itemId: i.itemId, receivedQty: i.expectedQty, damageQty: 0 }))
}

async function handleReceive() {
  if (!receiveRow.value) return
  await act(async () => {
    await receiveAsn(receiveRow.value!.asnId, receiveLines.value)
    receiveRow.value = null
  })
}

async function showDiffs(row: AsnRow) {
  await act(async () => {
    const result = await getDiffs({ asnId: row.asnId })
    diffs.value = result.rows
    diffAsnNo.value = row.asnNo
  })
}

async function handleConfirm(diff: ReceivingDiff, approved: boolean) {
  await act(async () => {
    await confirmDiff(diff.diffId, approved)
    if (receiveRow.value) await showDiffs(receiveRow.value)
    else if (diffAsnNo.value) {
      const row = rows.value.find(x => x.asnNo === diffAsnNo.value)
      if (row) await showDiffs(row)
    }
  })
}
</script>

<template>
  <div>
    <PageHeader title="ASN 预约到货" :sub="`共 ${total} 张预约单 / 差异确认前不写库存`">
      <template #actions>
        <button class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0" @click="openCreate">
          <Plus :size="13" /> 新建 ASN
        </button>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>

    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="flex items-center justify-between rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">
        <span>{{ errorMsg }}</span>
        <button class="cursor-pointer border-0 bg-transparent text-destructive" @click="errorMsg = ''"><X :size="13" /></button>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex flex-wrap items-center gap-2">
        <select v-model="statusFilter" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="loadData">
          <option value="">全部状态</option>
          <option v-for="(label, key) in ASN_STATUS" :key="key" :value="key">{{ label }}</option>
        </select>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="loadData">刷新</button>
        <span class="ml-auto text-[11px] text-muted-foreground">短装 / 溢装 / 破损需确认后才过账</span>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="flex items-center justify-center py-16 text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead>
            <tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">ASN 单号</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">头程 / 仓库</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">库存属性</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">预计到港</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">明细（预期/实收）</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">状态</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="row in rows" :key="row.asnId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)] transition-colors">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.asnNo }}</td>
              <td class="px-3 py-2.5 text-[11px] text-muted-foreground">#{{ row.headwayShipmentId ?? '—' }} / WH-{{ row.warehouseId }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ row.stockType }}</td>
              <td class="px-3 py-2.5 text-[11px] text-muted-foreground">{{ row.expectedArrivalAt.slice(0, 10) }}</td>
              <td class="px-3 py-2.5 text-[11px] font-mono-tnum text-foreground">
                <div>{{ row.items.reduce((s, i) => s + i.expectedQty, 0) }} / {{ row.items.reduce((s, i) => s + i.receivedQty, 0) }}</div>
                <div class="mt-1 flex flex-wrap gap-x-2 gap-y-0.5">
                  <button
                    v-for="item in row.items"
                    :key="item.itemId"
                    class="border-0 bg-transparent p-0 cursor-pointer text-left text-[11px] text-muted-foreground hover:text-primary hover:underline disabled:cursor-default disabled:hover:text-muted-foreground disabled:hover:no-underline"
                    :disabled="!item.plmProductId"
                    :title="item.plmProductId ? '查看 PLM 商品详情' : '该明细未关联 PLM 商品'"
                    @click="openProduct(item.plmProductId)"
                  >{{ item.productName }}</button>
                </div>
              </td>
              <td class="px-3 py-2.5 text-[12px]"><span class="inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium bg-primary-soft text-primary-soft-fg">{{ ASN_STATUS[row.status] || row.status }}</span></td>
              <td class="px-3 py-2.5 text-[12px] whitespace-nowrap">
                <button v-if="row.status === 'scheduled'" class="border-0 bg-transparent cursor-pointer text-primary hover:underline mr-2 text-[11px]" @click="act(() => arriveAsn(row.asnId))">确认到港</button>
                <button v-if="row.status === 'arrived'" class="border-0 bg-transparent cursor-pointer text-primary hover:underline mr-2 text-[11px]" @click="act(() => generateInbound(row.asnId))">生成入库</button>
                <button v-if="row.status === 'receiving'" class="border-0 bg-transparent cursor-pointer text-primary hover:underline mr-2 text-[11px]" @click="openReceive(row)">登记实收</button>
                <button class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-foreground mr-2 text-[11px]" @click="showDiffs(row)">差异</button>
              </td>
            </tr>
            <tr v-if="rows.length === 0"><td colspan="7" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
          </tbody>
        </table>
      </div>

      <div v-if="diffAsnNo" class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
        <div class="flex items-center justify-between mb-3">
          <h3 class="text-[13px] font-semibold text-foreground">{{ diffAsnNo }} · 收货差异</h3>
          <button class="border-0 bg-transparent cursor-pointer text-muted-foreground" @click="diffAsnNo = ''"><X :size="14" /></button>
        </div>
        <table class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 border-b border-border">类型</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 border-b border-border">数量</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 border-b border-border">状态</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="d in filteredRows" :key="d.diffId" class="border-b border-border last:border-0">
              <td class="px-3 py-2 text-[12px] text-foreground">{{ DIFF_TYPE[d.diffType] || d.diffType }}</td>
              <td class="px-3 py-2 text-[12px] font-mono-tnum text-foreground">{{ d.diffQty }}</td>
              <td class="px-3 py-2 text-[12px] text-muted-foreground">{{ d.status }}</td>
              <td class="px-3 py-2 text-[12px]">
                <template v-if="d.status === 'pending'">
                  <button class="border-0 bg-transparent cursor-pointer text-primary hover:underline mr-2 text-[11px]" @click="handleConfirm(d, true)">接受实收</button>
                  <button class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-destructive text-[11px]" @click="handleConfirm(d, false)">驳回</button>
                </template>
                <span v-else class="text-muted-foreground">—</span>
              </td>
            </tr>
            <tr v-if="filteredRows.length === 0"><td colspan="4" class="text-center py-6 text-[12px] text-muted-foreground">暂无差异</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- 新建 ASN -->
    <div v-if="dialogOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="dialogOpen = false">
      <div class="w-full max-w-xl bg-card border border-border rounded-[var(--radius-lg)] shadow-xl">
        <div class="flex items-center justify-between px-5 py-3.5 border-b border-border">
          <h2 class="text-[15px] font-semibold text-foreground">新建 ASN 预约到货</h2>
          <button class="border-0 bg-transparent cursor-pointer text-muted-foreground" @click="dialogOpen = false"><X :size="16" /></button>
        </div>
        <div class="p-5 grid grid-cols-2 gap-3">
          <div><label class="block text-[12px] font-medium mb-1.5">目的仓 ID</label><input v-model.number="createForm.warehouseId" type="number" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground" /></div>
          <div><label class="block text-[12px] font-medium mb-1.5">关联头程单 ID</label><input v-model.number="createForm.headwayShipmentId" type="number" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground" /></div>
          <div><label class="block text-[12px] font-medium mb-1.5">库存属性</label><select v-model="createForm.stockType" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground"><option value="duty_paid">完税 duty_paid</option><option value="bonded">保税 bonded</option></select></div>
          <div><label class="block text-[12px] font-medium mb-1.5">预计到港</label><input v-model="createForm.expectedArrivalAt" type="datetime-local" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground" /></div>
          <div class="col-span-2">
            <div class="flex items-center justify-between mb-1.5"><label class="block text-[12px] font-medium">预约明细</label><button class="border-0 bg-transparent cursor-pointer text-primary text-[12px]" @click="createForm.items.push({ plmProductId: null, productName: '', productCode: '', expectedQty: 0 })">+ 添加</button></div>
            <div v-for="(item, idx) in createForm.items" :key="idx" class="flex gap-2 mb-1.5">
              <input v-model.number="item.plmProductId" type="number" placeholder="PLM ID" class="w-24 h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground" />
              <input v-model="item.productName" type="text" placeholder="商品名称" class="flex-1 h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground" />
              <input v-model.number="item.expectedQty" type="number" min="0" placeholder="预期数量" class="w-28 h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground" />
              <button class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-destructive" @click="createForm.items.splice(idx, 1)"><X :size="13" /></button>
            </div>
          </div>
          <div class="col-span-2"><label class="block text-[12px] font-medium mb-1.5">备注</label><input v-model="createForm.remark" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground" /></div>
        </div>
        <div class="flex justify-end gap-2 px-5 py-3.5 border-t border-border">
          <button class="h-8 px-4 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="dialogOpen = false">取消</button>
          <button class="h-8 px-4 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="handleCreate">保存</button>
        </div>
      </div>
    </div>

    <!-- 登记实收 -->
    <div v-if="receiveRow" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="receiveRow = null">
      <div class="w-full max-w-xl bg-card border border-border rounded-[var(--radius-lg)] shadow-xl">
        <div class="flex items-center justify-between px-5 py-3.5 border-b border-border">
          <h2 class="text-[15px] font-semibold text-foreground">登记实收 · {{ receiveRow.asnNo }}</h2>
          <button class="border-0 bg-transparent cursor-pointer text-muted-foreground" @click="receiveRow = null"><X :size="16" /></button>
        </div>
        <div class="p-5">
          <div v-for="(line, idx) in receiveLines" :key="line.itemId" class="flex items-center gap-3 mb-2 text-[12px]">
            <span class="flex-1 truncate text-foreground">{{ receiveRow.items[idx].productName }}（预期 {{ receiveRow.items[idx].expectedQty }}）</span>
            <input v-model.number="line.receivedQty" type="number" min="0" placeholder="实收" class="w-24 h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground" />
            <input v-model.number="line.damageQty" type="number" min="0" placeholder="破损" class="w-24 h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground" />
          </div>
          <p class="text-[11px] text-muted-foreground mt-3">有短装 / 溢装 / 破损时生成待确认差异，确认前库存不变动。</p>
        </div>
        <div class="flex justify-end gap-2 px-5 py-3.5 border-t border-border">
          <button class="h-8 px-4 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="receiveRow = null">取消</button>
          <button class="h-8 px-4 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="handleReceive">提交实收</button>
        </div>
      </div>
    </div>

    <ProductDetailDrawer :open="drawerOpen" :product-id="drawerProductId" @close="drawerOpen = false" />
  </div>
</template>
