<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { Boxes, ScanLine, X, Ban, PackageCheck, RefreshCw } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getKittingBoard, listWaves, releaseWave, scanPick, handoverWave, cancelWave } from '@/api/production'
import type { KittingBoardRow, PickWave } from '@/api/production'
import { getWarehouseList } from '@/api/warehouse'

const kitting = ref<KittingBoardRow[]>([])
const waves = ref<PickWave[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: waves, pageKey: 'wms-production-productionpickingview', tabPath: '/production-picking' })
const loading = ref(false)
const errorMsg = ref('')
const mainWhId = ref<number>(3)

async function load() {
  loading.value = true; errorMsg.value = ''
  try {
    const [k, w] = await Promise.all([getKittingBoard(), listWaves()])
    kitting.value = k.rows; waves.value = w.rows
  } catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(async () => {
  try {
    const whs = await getWarehouseList({ pageNum: 1, pageSize: 100 })
    const main = whs.rows.find(w => w.warehouseCode === 'WH-003')
    if (main) mainWhId.value = main.warehouseId
  } catch { /* 用默认 3 */ }
  await load()
})

function lightClass(l: string) { return l === 'green' ? 'bg-emerald-500' : l === 'yellow' ? 'bg-amber-500' : 'bg-red-500' }
const statusLabel: Record<string, string> = { released: '已释放', picking: '拣选中', handed_over: '已交接', cancelled: '已取消' }

async function doRelease(row: KittingBoardRow) {
  try { await releaseWave(mainWhId.value, row.workOrderCode); await load() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '释放失败' }
}
async function doCancel(w: PickWave) {
  try { await cancelWave(w.waveId); await load() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '取消失败' }
}

// 扫码拣选
const scanOpen = ref(false); const scanWave = ref<PickWave | null>(null)
const scanMat = ref(''); const scanQty = ref<number>(0); const scanErr = ref(''); const scanning = ref(false)
function openScan(w: PickWave) { scanWave.value = w; scanMat.value = w.items[0]?.materialCode ?? ''; scanQty.value = 0; scanErr.value = ''; scanOpen.value = true }
async function doScan() {
  if (!scanWave.value) return
  scanning.value = true; scanErr.value = ''
  try { await scanPick(scanWave.value.waveId, scanMat.value, scanQty.value); scanOpen.value = false; await load() }
  catch (e) { scanErr.value = e instanceof Error ? e.message : '扫码失败' }
  finally { scanning.value = false }
}

// 交接
const handOpen = ref(false); const handWave = ref<PickWave | null>(null)
const feedDoc = ref(''); const handErr = ref(''); const handing = ref(false)
function openHandover(w: PickWave) { handWave.value = w; feedDoc.value = ''; handErr.value = ''; handOpen.value = true }
async function doHandover() {
  if (!handWave.value) return
  handing.value = true; handErr.value = ''
  try { await handoverWave(handWave.value.waveId, feedDoc.value.trim()); handOpen.value = false; await load() }
  catch (e) { handErr.value = e instanceof Error ? e.message : '交接失败' }
  finally { handing.value = false }
}
function progress(w: PickWave) { return w.items.filter(i => i.pickedQty >= i.requiredQty).length }
</script>

<template>
  <div>
    <PageHeader title="齐套发料" sub="MES 计划 → BOM 展开 → 齐套看板绿色触发配套拣选波次 · 交接区扫投料单逐件确认，漏扫不放行">
      <template #actions>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="load"><RefreshCw :size="12" class="inline mr-1" :class="loading && 'animate-spin'" />刷新</button>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>
    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>

      <!-- 齐套看板 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="px-4 py-2.5 border-b border-border flex items-center gap-2"><Boxes :size="14" class="text-primary" /><span class="text-[13px] font-semibold text-foreground">齐套看板</span><span class="text-[11px] text-muted-foreground">绿色可配料 · 余料优先领用</span></div>
        <table class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">工单 / 成品</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">计划量</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">齐套率</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">缺料</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="row in kitting" :key="row.workOrderCode" class="border-b border-border last:border-0">
              <td class="px-3 py-2.5 text-[12px]"><span class="inline-flex items-center gap-1.5"><span :class="['w-2 h-2 rounded-full', lightClass(row.light)]"></span><span class="font-mono-tnum text-foreground">{{ row.workOrderCode }}</span></span><div class="text-muted-foreground text-[11px] ml-3.5">{{ row.productName }}</div></td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ row.plannedQty }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ (row.kittingRate * 100).toFixed(0) }}%</td>
              <td class="px-3 py-2.5 text-[11px] text-muted-foreground"><span v-if="row.shortages.length === 0" class="text-emerald-600">无</span><span v-else class="text-destructive">{{ row.shortages.map(s => `${s.materialCode} 缺 ${s.shortage}`).join('、') }}</span></td>
              <td class="px-3 py-2.5 text-right"><button v-if="row.kittingComplete && !row.latestWave" class="px-2 py-1 rounded-[var(--radius)] border border-primary/40 bg-card text-[11px] text-primary cursor-pointer" @click="doRelease(row)"><PackageCheck :size="11" class="inline mr-0.5" />释放波次</button><span v-else-if="row.latestWave" class="text-[11px] text-muted-foreground font-mono-tnum">{{ row.latestWave.waveNo }}</span><span v-else class="text-[11px] text-muted-foreground">缺料</span></td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- 波次列表 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="px-4 py-2.5 border-b border-border flex items-center gap-2"><ScanLine :size="14" class="text-primary" /><span class="text-[13px] font-semibold text-foreground">配套拣选波次</span></div>
        <table class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">波次 / 工单</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">物料进度</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">投料单</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">状态</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="w in filteredRows" :key="w.waveId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[12px]"><div class="font-mono-tnum text-foreground">{{ w.waveNo }}</div><div class="text-muted-foreground text-[11px]">{{ w.workOrderCode }} · {{ w.productName }}</div></td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ progress(w) }}/{{ w.items.length }} <span class="text-muted-foreground text-[11px]">项扫齐</span></td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ w.feedDocNo ?? '—' }}</td>
              <td class="px-3 py-2.5 text-[12px]"><span :class="w.status === 'handed_over' ? 'text-emerald-600' : w.status === 'cancelled' ? 'text-muted-foreground' : 'text-primary'">{{ statusLabel[w.status] ?? w.status }}</span></td>
              <td class="px-3 py-2.5 text-right">
                <div v-if="w.status === 'released' || w.status === 'picking'" class="flex justify-end gap-1">
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-primary/40 bg-card text-[11px] text-primary cursor-pointer" @click="openScan(w)"><ScanLine :size="11" class="inline mr-0.5" />扫码</button>
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-emerald-500/40 bg-card text-[11px] text-emerald-600 cursor-pointer" @click="openHandover(w)">交接</button>
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[11px] text-muted-foreground cursor-pointer" @click="doCancel(w)"><Ban :size="11" class="inline" /></button>
                </div>
                <span v-else class="text-[12px] text-muted-foreground">—</span>
              </td>
            </tr>
            <tr v-if="waves.length === 0"><td colspan="5" class="text-center py-12 text-[13px] text-muted-foreground">暂无波次，先从齐套看板释放</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- 扫码拣选 -->
    <div v-if="scanOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="scanOpen = false">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-full max-w-md shadow-lg">
        <div class="px-4 py-3 border-b border-border flex items-center justify-between">
          <div class="text-[14px] font-semibold text-foreground flex items-center gap-2"><ScanLine :size="15" class="text-primary" />扫码拣选 · {{ scanWave?.waveNo }}</div>
          <button class="text-muted-foreground hover:text-foreground border-0 bg-transparent cursor-pointer" @click="scanOpen = false"><X :size="16" /></button>
        </div>
        <div class="p-4 space-y-3">
          <div class="text-[11px] text-muted-foreground space-y-1">
            <div v-for="i in scanWave?.items" :key="i.itemId" class="flex justify-between font-mono-tnum"><span>{{ i.materialCode }}<span v-if="i.remnantQty > 0" class="text-primary"> (余料 {{ i.remnantQty }})</span></span><span :class="i.pickedQty >= i.requiredQty ? 'text-emerald-600' : 'text-foreground'">{{ i.pickedQty }}/{{ i.requiredQty }}</span></div>
          </div>
          <div>
            <label class="text-[11px] text-muted-foreground block mb-1">物料码</label>
            <select v-model="scanMat" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground">
              <option v-for="i in scanWave?.items" :key="i.itemId" :value="i.materialCode">{{ i.materialCode }} · {{ i.materialName }}</option>
            </select>
          </div>
          <div>
            <label class="text-[11px] text-muted-foreground block mb-1">本次扫码数量</label>
            <input v-model.number="scanQty" type="number" min="0" step="0.01" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground font-mono-tnum" />
          </div>
          <div v-if="scanErr" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive flex items-start gap-2"><Ban :size="13" class="mt-0.5 shrink-0" />{{ scanErr }}</div>
        </div>
        <div class="px-4 py-3 border-t border-border flex justify-end gap-2">
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="scanOpen = false">取消</button>
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0 disabled:opacity-50" :disabled="scanning || scanQty <= 0" @click="doScan">{{ scanning ? '记录中...' : '记录扫码' }}</button>
        </div>
      </div>
    </div>

    <!-- 交接 -->
    <div v-if="handOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="handOpen = false">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-full max-w-md shadow-lg">
        <div class="px-4 py-3 border-b border-border flex items-center justify-between">
          <div class="text-[14px] font-semibold text-foreground flex items-center gap-2"><PackageCheck :size="15" class="text-emerald-600" />交接放行 · {{ handWave?.waveNo }}</div>
          <button class="text-muted-foreground hover:text-foreground border-0 bg-transparent cursor-pointer" @click="handOpen = false"><X :size="16" /></button>
        </div>
        <div class="p-4 space-y-3">
          <div class="text-[12px] text-muted-foreground">扫投料单号，系统逐件核对「单、料、量」一致才放行；漏扫不放行。交接后库存所有权由仓库转车间。</div>
          <div>
            <label class="text-[11px] text-muted-foreground block mb-1">投料单号</label>
            <input v-model="feedDoc" placeholder="如 TL-CM-001" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground font-mono-tnum" />
          </div>
          <div v-if="handErr" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive flex items-start gap-2"><Ban :size="13" class="mt-0.5 shrink-0" />{{ handErr }}</div>
        </div>
        <div class="px-4 py-3 border-t border-border flex justify-end gap-2">
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="handOpen = false">取消</button>
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-emerald-600 text-white text-[12px] cursor-pointer border-0 disabled:opacity-50" :disabled="handing || !feedDoc" @click="doHandover">{{ handing ? '核对中...' : '确认交接' }}</button>
        </div>
      </div>
    </div>
  </div>
</template>