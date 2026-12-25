<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted, reactive } from 'vue'
import { Undo2, ScanLine, X, Ban, RefreshCw, Plus, Recycle } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { listReturns, createReturn, scanReceive, closeReturn, listRemnants } from '@/api/production'
import type { MaterialReturn, Remnant, CloseReturnItem } from '@/api/production'
import { getWarehouseList } from '@/api/warehouse'

const returns = ref<MaterialReturn[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: returns, pageKey: 'wms-production-materialreturnview', tabPath: '/material-return' })
const remnants = ref<Remnant[]>([])
const loading = ref(false)
const errorMsg = ref('')
const mainWhId = ref<number>(3)

async function load() {
  loading.value = true; errorMsg.value = ''
  try {
    const [r, rm] = await Promise.all([listReturns(), listRemnants()])
    returns.value = r.rows; remnants.value = rm.rows
  } catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(async () => {
  try {
    const whs = await getWarehouseList({ pageNum: 1, pageSize: 100 })
    const main = whs.rows.find(w => w.warehouseCode === 'WH-003')
    if (main) mainWhId.value = main.warehouseId
  } catch { /* 默认 3 */ }
  await load()
})

const statusLabel: Record<string, string> = { requested: '待接收', receiving: '接收中', received: '已接收', closed: '已闭环', cancelled: '已取消' }

// 建单
const createOpen = ref(false); const createWo = ref('WO-EY-002'); const createQty = ref<number>(90); const creating = ref(false)
async function doCreate() {
  creating.value = true
  try { await createReturn(mainWhId.value, createWo.value, createQty.value); createOpen.value = false; await load() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '建单失败' }
  finally { creating.value = false }
}

// 扫码接收
const recvOpen = ref(false); const recvRet = ref<MaterialReturn | null>(null)
const recvMat = ref(''); const recvQty = ref<number>(0); const recvErr = ref(''); const recving = ref(false)
function openRecv(r: MaterialReturn) { recvRet.value = r; recvMat.value = r.items[0]?.materialCode ?? ''; recvQty.value = 0; recvErr.value = ''; recvOpen.value = true }
async function doRecv() {
  if (!recvRet.value) return
  recving.value = true; recvErr.value = ''
  try { await scanReceive(recvRet.value.returnId, recvMat.value, recvQty.value); recvOpen.value = false; await load() }
  catch (e) { recvErr.value = e instanceof Error ? e.message : '接收失败' }
  finally { recving.value = false }
}

// 闭环
const closeOpen = ref(false); const closeRet = ref<MaterialReturn | null>(null)
const closeInputs = reactive<CloseReturnItem[]>([]); const closeErr = ref(''); const closing = ref(false)
const closeWarnings = ref<string[]>([])
function openClose(r: MaterialReturn) {
  closeRet.value = r; closeErr.value = ''; closeWarnings.value = []
  closeInputs.length = 0
  for (const i of r.items) closeInputs.push({ materialCode: i.materialCode, overConsumptionReason: '', remnantQty: 0, remnantSpec: '' })
  closeOpen.value = true
}
function itemOf(code: string) { return closeRet.value?.items.find(i => i.materialCode === code) }
async function doClose() {
  if (!closeRet.value) return
  closing.value = true; closeErr.value = ''
  try {
    const res = await closeReturn(closeRet.value.returnId, closeInputs.map(i => ({ ...i, remnantQty: i.remnantQty || 0 })))
    closeWarnings.value = res.warnings
    closeOpen.value = false; await load()
  } catch (e) { closeErr.value = e instanceof Error ? e.message : '闭环失败' }
  finally { closing.value = false }
}
</script>

<template>
  <div>
    <PageHeader title="退料与余料" sub="完工退料逐件扫码接收 · 对比 BOM 理论损耗，超耗需车间说明 · 边角余料赋码入专属货位优先领用">
      <template #actions>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="createOpen = true"><Plus :size="12" class="inline mr-1" />新建退料单</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="load"><RefreshCw :size="12" class="inline mr-1" :class="loading && 'animate-spin'" />刷新</button>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>
    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>
      <div v-if="closeWarnings.length" class="rounded-[var(--radius)] border border-amber-500/40 bg-amber-500/10 px-3 py-2 text-[12px] text-amber-600 space-y-1"><div v-for="(w, i) in closeWarnings" :key="i">{{ w }}</div></div>

      <!-- 退料单 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="px-4 py-2.5 border-b border-border flex items-center gap-2"><Undo2 :size="14" class="text-primary" /><span class="text-[13px] font-semibold text-foreground">退料单</span></div>
        <table class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">单号 / 工单</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">完工数</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">明细（应退 / 实退）</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">状态</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="r in filteredRows" :key="r.returnId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[12px]"><div class="font-mono-tnum text-foreground">{{ r.returnNo }}</div><div class="text-muted-foreground text-[11px]">{{ r.workOrderCode }} · {{ r.workshop }}</div></td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ r.completedQty }}</td>
              <td class="px-3 py-2.5 text-[11px] font-mono-tnum"><div v-for="i in r.items" :key="i.itemId" class="flex gap-1.5 items-center"><span class="text-muted-foreground">{{ i.materialCode }}</span><span class="text-foreground">{{ i.expectedRemnantQty }}/{{ i.returnedQty }}</span><span v-if="i.overConsumption" class="text-destructive">超耗{{ i.diffQty }}</span><span v-if="i.remnantCode" class="text-primary">余料{{ i.remnantQty }}</span></div></td>
              <td class="px-3 py-2.5 text-[12px]"><span :class="r.status === 'closed' ? 'text-emerald-600' : r.status === 'cancelled' ? 'text-muted-foreground' : 'text-primary'">{{ statusLabel[r.status] ?? r.status }}</span></td>
              <td class="px-3 py-2.5 text-right">
                <div v-if="r.status === 'requested' || r.status === 'receiving'" class="flex justify-end gap-1">
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-primary/40 bg-card text-[11px] text-primary cursor-pointer" @click="openRecv(r)"><ScanLine :size="11" class="inline mr-0.5" />接收</button>
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-emerald-500/40 bg-card text-[11px] text-emerald-600 cursor-pointer" @click="openClose(r)">闭环</button>
                </div>
                <span v-else class="text-[12px] text-muted-foreground">—</span>
              </td>
            </tr>
            <tr v-if="returns.length === 0"><td colspan="5" class="text-center py-12 text-[13px] text-muted-foreground">暂无退料单</td></tr>
          </tbody>
        </table>
      </div>

      <!-- 余料台账 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="px-4 py-2.5 border-b border-border flex items-center gap-2"><Recycle :size="14" class="text-primary" /><span class="text-[13px] font-semibold text-foreground">余料台账（专属货位 · 优先领用）</span></div>
        <table class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">余料码</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">物料 / 规格</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">数量</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">已预占</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">货位</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">状态</th>
          </tr></thead>
          <tbody>
            <tr v-for="rm in remnants" :key="rm.remnantId" class="border-b border-border last:border-0">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ rm.remnantCode }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ rm.materialName }} <span class="text-muted-foreground">{{ rm.materialCode }}</span><div v-if="rm.spec" class="text-[11px] text-muted-foreground">{{ rm.spec }}</div></td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ rm.quantity }} {{ rm.unit }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-muted-foreground">{{ rm.reservedQty }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ rm.locationCode }}</td>
              <td class="px-3 py-2.5 text-[12px]"><span :class="rm.status === 'in_stock' ? 'text-emerald-600' : 'text-muted-foreground'">{{ rm.status === 'in_stock' ? '在库' : rm.status === 'consumed' ? '已用尽' : rm.status }}</span></td>
            </tr>
            <tr v-if="remnants.length === 0"><td colspan="6" class="text-center py-12 text-[13px] text-muted-foreground">暂无余料</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- 建单 -->
    <div v-if="createOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="createOpen = false">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-full max-w-md shadow-lg">
        <div class="px-4 py-3 border-b border-border flex items-center justify-between"><div class="text-[14px] font-semibold text-foreground">新建退料单</div><button class="text-muted-foreground hover:text-foreground border-0 bg-transparent cursor-pointer" @click="createOpen = false"><X :size="16" /></button></div>
        <div class="p-4 space-y-3">
          <div><label class="text-[11px] text-muted-foreground block mb-1">工单号</label><select v-model="createWo" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground"><option>WO-EY-001</option><option>WO-EY-002</option><option>WO-EY-003</option></select></div>
          <div><label class="text-[11px] text-muted-foreground block mb-1">完工数量（BOM 理论消耗按此卷积）</label><input v-model.number="createQty" type="number" min="1" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground font-mono-tnum" /></div>
        </div>
        <div class="px-4 py-3 border-t border-border flex justify-end gap-2"><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="createOpen = false">取消</button><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0 disabled:opacity-50" :disabled="creating || createQty <= 0" @click="doCreate">{{ creating ? '创建中...' : '创建' }}</button></div>
      </div>
    </div>

    <!-- 扫码接收 -->
    <div v-if="recvOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="recvOpen = false">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-full max-w-md shadow-lg">
        <div class="px-4 py-3 border-b border-border flex items-center justify-between"><div class="text-[14px] font-semibold text-foreground flex items-center gap-2"><ScanLine :size="15" class="text-primary" />扫码接收 · {{ recvRet?.returnNo }}</div><button class="text-muted-foreground hover:text-foreground border-0 bg-transparent cursor-pointer" @click="recvOpen = false"><X :size="16" /></button></div>
        <div class="p-4 space-y-3">
          <div><label class="text-[11px] text-muted-foreground block mb-1">物料码</label><select v-model="recvMat" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground"><option v-for="i in recvRet?.items" :key="i.itemId" :value="i.materialCode">{{ i.materialCode }} · 应退 {{ i.expectedRemnantQty }}</option></select></div>
          <div><label class="text-[11px] text-muted-foreground block mb-1">本次接收数量</label><input v-model.number="recvQty" type="number" min="0" step="0.01" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground font-mono-tnum" /></div>
          <div v-if="recvErr" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive flex items-start gap-2"><Ban :size="13" class="mt-0.5 shrink-0" />{{ recvErr }}</div>
        </div>
        <div class="px-4 py-3 border-t border-border flex justify-end gap-2"><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="recvOpen = false">取消</button><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0 disabled:opacity-50" :disabled="recving || recvQty <= 0" @click="doRecv">{{ recving ? '接收中...' : '确认接收' }}</button></div>
      </div>
    </div>

    <!-- 闭环 -->
    <div v-if="closeOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="closeOpen = false">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-full max-w-lg shadow-lg max-h-[85vh] overflow-y-auto">
        <div class="px-4 py-3 border-b border-border flex items-center justify-between"><div class="text-[14px] font-semibold text-foreground">退料闭环 · {{ closeRet?.returnNo }}</div><button class="text-muted-foreground hover:text-foreground border-0 bg-transparent cursor-pointer" @click="closeOpen = false"><X :size="16" /></button></div>
        <div class="p-4 space-y-3">
          <div class="text-[12px] text-muted-foreground">差异 = 实退 − 应退。超耗（&lt;0）必须车间说明原因；偏多（&gt;0）提示核查漏发/错发。余料部分赋码入专属货位。</div>
          <div v-for="(inp, idx) in closeInputs" :key="inp.materialCode" class="border border-border rounded-[var(--radius)] p-3 space-y-2">
            <div class="flex items-center justify-between text-[12px]"><span class="font-mono-tnum text-foreground">{{ inp.materialCode }}</span><span class="font-mono-tnum text-muted-foreground">应退 {{ itemOf(inp.materialCode)?.expectedRemnantQty }} · 实退 {{ itemOf(inp.materialCode)?.returnedQty }} · <span :class="(itemOf(inp.materialCode)?.diffQty ?? 0) < 0 ? 'text-destructive' : 'text-foreground'">差异 {{ itemOf(inp.materialCode)?.diffQty }}</span></span></div>
            <div v-if="itemOf(inp.materialCode)?.overConsumption"><label class="text-[11px] text-destructive block mb-1">超耗原因（必填）</label><input v-model="closeInputs[idx].overConsumptionReason" placeholder="车间说明，如试模额外消耗" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-destructive/40 bg-background text-[12px] text-foreground" /></div>
            <div class="flex gap-2">
              <div class="flex-1"><label class="text-[11px] text-muted-foreground block mb-1">其中余料数量</label><input v-model.number="closeInputs[idx].remnantQty" type="number" min="0" step="0.01" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground font-mono-tnum" /></div>
              <div class="flex-1"><label class="text-[11px] text-muted-foreground block mb-1">余料规格</label><input v-model="closeInputs[idx].remnantSpec" placeholder="如裁切余料" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" /></div>
            </div>
          </div>
          <div v-if="closeErr" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive flex items-start gap-2"><Ban :size="13" class="mt-0.5 shrink-0" />{{ closeErr }}</div>
        </div>
        <div class="px-4 py-3 border-t border-border flex justify-end gap-2"><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="closeOpen = false">取消</button><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-emerald-600 text-white text-[12px] cursor-pointer border-0 disabled:opacity-50" :disabled="closing" @click="doClose">{{ closing ? '闭环中...' : '确认闭环' }}</button></div>
      </div>
    </div>
  </div>
</template>