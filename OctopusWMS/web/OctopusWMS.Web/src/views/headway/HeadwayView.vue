<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { Plus, Pencil, Trash2, Search, X } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import {
  getHeadwayList, getHeadwayTransitions, createHeadway, updateHeadway,
  transitionHeadway, deleteHeadway,
} from '@/api/headway'
import type { HeadwayRow, HeadwayInput } from '@/api/headway/types'
import { HEADWAY_STATUS, HEADWAY_MODE, STOCK_TYPE_LABEL } from '@/api/headway/types'

const rows = ref<HeadwayRow[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-headway-headwayview', tabPath: '/headway' })
const total = ref(0)
const keyword = ref('')
const statusFilter = ref('')
const modeFilter = ref('')
const transitions = ref<Record<string, string[]>>({})
const loading = ref(false)
const errorMsg = ref('')

const dialogOpen = ref(false)
const saving = ref(false)

function emptyForm(): HeadwayInput {
  return {
    transportMode: 'sea', incoterm: 'DDP', stockType: 'unknown', originWarehouseId: 1, destinationWarehouseId: 4,
    carrier: '', vesselOrFlight: '', blNo: '', packingListNo: '',
    packageCount: 0, grossWeight: 0, departureAt: null, eta: null,
    status: 'planned', remark: '', items: [],
  }
}
const form = ref<HeadwayInput>(emptyForm())

async function loadData() {
  loading.value = true
  errorMsg.value = ''
  try {
    const result = await getHeadwayList({
      keyword: keyword.value || undefined,
      status: statusFilter.value || undefined,
      transportMode: modeFilter.value || undefined,
    })
    rows.value = result.rows
    total.value = result.total
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '加载失败'
    rows.value = []
  } finally {
    loading.value = false
  }
}

onMounted(async () => {
  try { transitions.value = await getHeadwayTransitions() } catch { /* 降级：不显示流转按钮 */ }
  await loadData()
})

function reset() {
  keyword.value = ''; statusFilter.value = ''; modeFilter.value = ''
  loadData()
}

function openCreate() {
  editingId.value = null
  form.value = emptyForm()
  dialogOpen.value = true
}

function openEdit(row: HeadwayRow) {
  editingId.value = row.shipmentId
  form.value = {
    transportMode: row.transportMode, incoterm: row.incoterm, stockType: row.stockType, originWarehouseId: row.originWarehouseId,
    destinationWarehouseId: row.destinationWarehouseId, carrier: row.carrier,
    vesselOrFlight: row.vesselOrFlight, blNo: row.blNo, packingListNo: row.packingListNo,
    packageCount: row.packageCount, grossWeight: row.grossWeight,
    departureAt: row.departureAt, eta: row.eta, status: row.status, remark: row.remark,
    items: row.items.map(i => ({ plmProductId: i.plmProductId, productName: i.productName, quantity: i.quantity, packageCount: i.packageCount })),
  }
  dialogOpen.value = true
}

async function handleSubmit() {
  saving.value = true
  errorMsg.value = ''
  try {
    if (editingId.value) await updateHeadway(editingId.value, form.value)
    else await createHeadway(form.value)
    dialogOpen.value = false
    await loadData()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '保存失败'
  } finally {
    saving.value = false
  }
}

const editingId = ref<number | null>(null)

function addItem() {
  form.value.items.push({ plmProductId: null, productName: '', quantity: 0, packageCount: 0 })
}

function removeItem(index: number) {
  form.value.items.splice(index, 1)
}

async function handleTransition(row: HeadwayRow, status: string) {
  try {
    await transitionHeadway(row.shipmentId, status)
    await loadData()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '状态流转失败'
  }
}

async function handleDelete(row: HeadwayRow) {
  if (!window.confirm(`确认删除运输单 ${row.shipmentNo}？`)) return
  try {
    await deleteHeadway(row.shipmentId)
    await loadData()
  } catch (e) {
    errorMsg.value = e instanceof Error ? e.message : '删除失败'
  }
}
</script>

<template>
  <div>
    <PageHeader title="头程运输单" :sub="`共 ${total} 票在途/到港运输单`">
      <template #actions>
        <button
          class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
          @click="openCreate"
        >
          <Plus :size="13" />
          新建运输单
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
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground" />
          <input v-model="keyword" type="text" placeholder="搜索单号 / 提单号 / 承运商..." class="h-[var(--row-h)] w-60 pl-8 pr-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none" @keyup.enter="loadData" />
        </div>
        <select v-model="modeFilter" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="loadData">
          <option value="">全部运输方式</option>
          <option v-for="(label, key) in HEADWAY_MODE" :key="key" :value="key">{{ label }}</option>
        </select>
        <select v-model="statusFilter" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="loadData">
          <option value="">全部状态</option>
          <option v-for="(label, key) in HEADWAY_STATUS" :key="key" :value="key">{{ label }}</option>
        </select>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="loadData">搜索</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="reset">重置</button>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="flex items-center justify-center py-16 text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead>
            <tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">运输单号</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">方式 / 承运商</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">起运仓 → 目的仓</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">提单 / 装箱单</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">件数 / 毛重</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">ETA</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">状态</th>
              <th class="text-left text-[11px] uppercase tracking-[0.04em] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.shipmentId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)] transition-colors">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.shipmentNo }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ HEADWAY_MODE[row.transportMode] || row.transportMode }} <span class="text-muted-foreground">{{ row.carrier ? `/ ${row.carrier}` : '' }}</span></td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ row.originWarehouseId }} → {{ row.destinationWarehouseId }}</td>
              <td class="px-3 py-2.5 text-[11px] text-muted-foreground">{{ row.blNo || '—' }} / {{ row.packingListNo || '—' }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.packageCount }} / {{ row.grossWeight }}kg</td>
              <td class="px-3 py-2.5 text-[11px] text-muted-foreground">{{ row.eta ? row.eta.slice(0, 10) : '—' }}</td>
              <td class="px-3 py-2.5 text-[12px]"><span class="inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium bg-primary-soft text-primary-soft-fg">{{ HEADWAY_STATUS[row.status] || row.status }}</span></td>
              <td class="px-3 py-2.5 text-[12px] whitespace-nowrap">
                <button v-for="next in (transitions[row.status] || [])" :key="next" class="border-0 bg-transparent cursor-pointer text-primary hover:underline mr-2 text-[11px]" @click="handleTransition(row, next)">→{{ HEADWAY_STATUS[next] || next }}</button>
                <button class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-foreground mr-2" title="编辑" @click="openEdit(row)"><Pencil :size="13" /></button>
                <button class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-destructive" title="删除" @click="handleDelete(row)"><Trash2 :size="13" /></button>
              </td>
            </tr>
            <tr v-if="rows.length === 0">
              <td colspan="8" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <div v-if="dialogOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="dialogOpen = false">
      <div class="w-full max-w-2xl max-h-[90vh] overflow-y-auto bg-card border border-border rounded-[var(--radius-lg)] shadow-xl">
        <div class="flex items-center justify-between px-5 py-3.5 border-b border-border">
          <h2 class="text-[15px] font-semibold text-foreground">{{ editingId ? '编辑运输单' : '新建运输单' }}</h2>
          <button class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-foreground" @click="dialogOpen = false"><X :size="16" /></button>
        </div>
        <div class="p-5 grid grid-cols-2 gap-3">
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">运输方式</label>
            <select v-model="form.transportMode" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
              <option v-for="(label, key) in HEADWAY_MODE" :key="key" :value="key">{{ label }}</option>
            </select>
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">贸易术语（Incoterm）</label>
            <select v-model="form.incoterm" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
              <option value="DDP">DDP - 完税交货（卖方承担税费）</option>
              <option value="DDU">DDU - 未完税交货（买方承担税费）</option>
            </select>
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">库存属性（在途权威来源）</label>
            <select v-model="form.stockType" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary">
              <option v-for="(label, key) in STOCK_TYPE_LABEL" :key="key" :value="key">{{ label }}</option>
            </select>
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">承运商</label>
            <input v-model="form.carrier" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">起运仓 ID</label>
            <input v-model.number="form.originWarehouseId" type="number" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">目的仓 ID</label>
            <input v-model.number="form.destinationWarehouseId" type="number" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">提单号 / 运单号</label>
            <input v-model="form.blNo" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">装箱单号</label>
            <input v-model="form.packingListNo" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">航次 / 航班</label>
            <input v-model="form.vesselOrFlight" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
          <div>
            <label class="block text-[12px] font-medium text-foreground mb-1.5">件数 / 毛重(kg)</label>
            <div class="flex gap-2">
              <input v-model.number="form.packageCount" type="number" min="0" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              <input v-model.number="form.grossWeight" type="number" min="0" step="0.01" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
            </div>
          </div>
          <div class="col-span-2">
            <div class="flex items-center justify-between mb-1.5">
              <label class="block text-[12px] font-medium text-foreground">货物明细</label>
              <button class="border-0 bg-transparent cursor-pointer text-primary text-[12px]" @click="addItem">+ 添加明细</button>
            </div>
            <div v-for="(item, idx) in form.items" :key="idx" class="flex gap-2 mb-1.5 items-center">
              <input v-model.number="item.plmProductId" type="number" placeholder="PLM ID" class="w-24 h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              <input v-model="item.productName" type="text" placeholder="商品名称" class="flex-1 h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              <input v-model.number="item.quantity" type="number" min="0" placeholder="数量" class="w-24 h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              <input v-model.number="item.packageCount" type="number" min="0" placeholder="件数" class="w-20 h-8 px-2 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
              <button class="border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-destructive" @click="removeItem(idx)"><X :size="13" /></button>
            </div>
            <div v-if="form.items.length === 0" class="text-[12px] text-muted-foreground py-1">暂无明细</div>
          </div>
          <div class="col-span-2">
            <label class="block text-[12px] font-medium text-foreground mb-1.5">备注</label>
            <input v-model="form.remark" type="text" class="w-full h-8 px-3 text-[13px] border border-border rounded-[var(--radius)] bg-background text-foreground focus:outline-none focus:ring-1 focus:ring-primary" />
          </div>
        </div>
        <div class="flex justify-end gap-2 px-5 py-3.5 border-t border-border">
          <button class="h-8 px-4 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="dialogOpen = false">取消</button>
          <button class="h-8 px-4 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] font-medium cursor-pointer border-0 disabled:opacity-50" :disabled="saving" @click="handleSubmit">{{ saving ? '保存中...' : '保存' }}</button>
        </div>
      </div>
    </div>
  </div>
</template>
