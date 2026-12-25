<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted, reactive } from 'vue'
import { ClipboardList, ScanLine, X, Ban, RefreshCw, Plus, FileCheck2, AlertTriangle } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { listCounts, generateCount, submitCount, confirmDiff, listAdjusts, applyAdjust } from '@/api/production'
import type { CycleCount, StockAdjust } from '@/api/production'
import { getWarehouseList } from '@/api/warehouse'

const counts = ref<CycleCount[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: counts, pageKey: 'wms-production-cyclecountview', tabPath: '/cycle-count' })
const adjusts = ref<StockAdjust[]>([])
const loading = ref(false)
const errorMsg = ref('')
const mainWhId = ref<number>(3)

async function load() {
  loading.value = true; errorMsg.value = ''
  try {
    const [c, a] = await Promise.all([listCounts(), listAdjusts()])
    counts.value = c.rows; adjusts.value = a.rows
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

const statusLabel: Record<string, string> = { pending: '待清点', counting: '清点中', diff_pending: '差异待确认', adjusting: '调整中', closed: '已闭环', cancelled: '已取消' }
const adjustStatusLabel: Record<string, string> = { pending: '待过账', applied: '已过账', cancelled: '已取消' }
const diffReasons: { value: string; label: string }[] = [
  { value: 'missed_outbound', label: '出库未记账' },
  { value: 'wrong_issue', label: '发料错误' },
  { value: 'return_not_posted', label: '退料未入账' },
  { value: 'receiving_error', label: '收货差错' },
  { value: 'other', label: '其他（备注说明）' },
]
function reasonLabel(v: string | null) { return diffReasons.find(r => r.value === v)?.label ?? v ?? '—' }
function hasDiff(c: CycleCount) { return c.items.some(i => i.diffQty !== 0) }

// 生成任务
const genOpen = ref(false); const genAbc = ref('A'); const generating = ref(false)
async function doGenerate() {
  generating.value = true
  try { await generateCount(mainWhId.value, genAbc.value); genOpen.value = false; await load() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '生成失败' }
  finally { generating.value = false }
}

// 录入实盘
const countOpen = ref(false); const countTask = ref<CycleCount | null>(null)
const countInputs = reactive<{ itemId: number; actualQty: number }[]>([])
const countErr = ref(''); const counting = ref(false)
function openCount(c: CycleCount) {
  countTask.value = c; countErr.value = ''
  countInputs.length = 0
  for (const i of c.items) countInputs.push({ itemId: i.itemId, actualQty: i.actualQty || i.bookQty })
  countOpen.value = true
}
function itemOf(itemId: number) { return countTask.value?.items.find(i => i.itemId === itemId) }
async function doCount() {
  if (!countTask.value) return
  counting.value = true; countErr.value = ''
  try { await submitCount(countTask.value.countId, countInputs.map(i => ({ ...i }))); countOpen.value = false; await load() }
  catch (e) { countErr.value = e instanceof Error ? e.message : '提交失败' }
  finally { counting.value = false }
}

// 差异确认
const diffOpen = ref(false); const diffTask = ref<CycleCount | null>(null)
const diffInputs = reactive<{ itemId: number; diffReason: string; refDocNo: string }[]>([])
const diffErr = ref(''); const diffing = ref(false)
function openDiff(c: CycleCount) {
  diffTask.value = c; diffErr.value = ''
  diffInputs.length = 0
  for (const i of c.items.filter(x => x.diffQty !== 0)) diffInputs.push({ itemId: i.itemId, diffReason: '', refDocNo: i.refDocNo ?? '' })
  diffOpen.value = true
}
async function doDiff() {
  if (!diffTask.value) return
  diffing.value = true; diffErr.value = ''
  try { await confirmDiff(diffTask.value.countId, diffInputs.map(i => ({ ...i }))); diffOpen.value = false; await load() }
  catch (e) { diffErr.value = e instanceof Error ? e.message : '确认失败' }
  finally { diffing.value = false }
}

// 过账
const applyingId = ref<number | null>(null)
async function doApply(a: StockAdjust) {
  applyingId.value = a.adjustId
  try { await applyAdjust(a.adjustId); await load() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '过账失败' }
  finally { applyingId.value = null }
}
</script>

<template>
  <div>
    <PageHeader title="循环盘点" sub="ABC 分类抽盘（A 每天 / B 每周 / C 每月）· 差异必选原因并关联单据 · 调整单当日过账闭环 · 连续差异自动预警">
      <template #actions>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="genOpen = true"><Plus :size="12" class="inline mr-1" />生成盘点任务</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="load"><RefreshCw :size="12" class="inline mr-1" :class="loading && 'animate-spin'" />刷新</button>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>
    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>

      <!-- 盘点任务 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="px-4 py-2.5 border-b border-border flex items-center gap-2"><ClipboardList :size="14" class="text-primary" /><span class="text-[13px] font-semibold text-foreground">盘点任务</span></div>
        <table class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">单号 / ABC</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">到期日</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">明细（账面 / 实盘 / 差异）</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">状态</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="c in filteredRows" :key="c.countId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[12px]"><div class="font-mono-tnum text-foreground">{{ c.countNo }}</div><div class="text-muted-foreground text-[11px]">{{ c.abcClass }} 类 · 每 {{ c.frequencyDays }} 天</div></td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ c.dueDate?.slice(0, 10) }}</td>
              <td class="px-3 py-2.5 text-[11px] font-mono-tnum"><div v-for="i in c.items" :key="i.itemId" class="flex gap-1.5 items-center"><span class="text-muted-foreground">{{ i.locationCode }} {{ i.productCode }}</span><span class="text-foreground">{{ i.bookQty }}/{{ i.actualQty }}</span><span v-if="i.diffQty !== 0" :class="i.diffQty < 0 ? 'text-destructive' : 'text-amber-600'">{{ i.diffQty > 0 ? '+' : '' }}{{ i.diffQty }}</span><span v-if="i.diffReason" class="text-primary">{{ reasonLabel(i.diffReason) }}</span></div></td>
              <td class="px-3 py-2.5 text-[12px]"><span :class="c.status === 'closed' ? 'text-emerald-600' : c.status === 'diff_pending' ? 'text-destructive' : c.status === 'cancelled' ? 'text-muted-foreground' : 'text-primary'">{{ statusLabel[c.status] ?? c.status }}</span></td>
              <td class="px-3 py-2.5 text-right">
                <div v-if="c.status === 'pending' || c.status === 'counting'" class="flex justify-end gap-1">
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-primary/40 bg-card text-[11px] text-primary cursor-pointer" @click="openCount(c)"><ScanLine :size="11" class="inline mr-0.5" />录入实盘</button>
                </div>
                <div v-else-if="c.status === 'diff_pending'" class="flex justify-end gap-1">
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-destructive/40 bg-card text-[11px] text-destructive cursor-pointer" @click="openDiff(c)"><AlertTriangle :size="11" class="inline mr-0.5" />差异确认</button>
                </div>
                <span v-else class="text-[12px] text-muted-foreground">—</span>
              </td>
            </tr>
            <tr v-if="counts.length === 0"><td colspan="5" class="text-center py-12 text-[13px] text-muted-foreground">暂无盘点任务</td></tr>
          </tbody>
        </table>
      </div>

      <!-- 调整单 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="px-4 py-2.5 border-b border-border flex items-center gap-2"><FileCheck2 :size="14" class="text-primary" /><span class="text-[13px] font-semibold text-foreground">库存调整单（差异闭环 · 当日过账）</span></div>
        <table class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">单号 / 来源</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">明细（差异 / 原因 / 关联单据）</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">状态</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="a in adjusts" :key="a.adjustId" class="border-b border-border last:border-0">
              <td class="px-3 py-2.5 text-[12px]"><div class="font-mono-tnum text-foreground">{{ a.adjustNo }}</div><div class="text-muted-foreground text-[11px]">{{ a.sourceRefNo }}</div></td>
              <td class="px-3 py-2.5 text-[11px] font-mono-tnum"><div v-for="i in a.items" :key="i.adjustItemId" class="flex gap-1.5 items-center"><span class="text-muted-foreground">{{ i.productCode }}</span><span :class="i.diffQty < 0 ? 'text-destructive' : 'text-amber-600'">{{ i.diffQty > 0 ? '+' : '' }}{{ i.diffQty }}</span><span class="text-primary">{{ reasonLabel(i.reason) }}</span><span v-if="i.refDocNo" class="text-muted-foreground">{{ i.refDocNo }}</span></div></td>
              <td class="px-3 py-2.5 text-[12px]"><span :class="a.status === 'applied' ? 'text-emerald-600' : a.status === 'cancelled' ? 'text-muted-foreground' : 'text-primary'">{{ adjustStatusLabel[a.status] ?? a.status }}</span></td>
              <td class="px-3 py-2.5 text-right">
                <button v-if="a.status === 'pending'" class="px-2 py-1 rounded-[var(--radius)] border border-emerald-500/40 bg-card text-[11px] text-emerald-600 cursor-pointer disabled:opacity-50" :disabled="applyingId === a.adjustId" @click="doApply(a)">{{ applyingId === a.adjustId ? '过账中...' : '过账' }}</button>
                <span v-else class="text-[12px] text-muted-foreground">—</span>
              </td>
            </tr>
            <tr v-if="adjusts.length === 0"><td colspan="4" class="text-center py-12 text-[13px] text-muted-foreground">暂无调整单</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- 生成任务 -->
    <div v-if="genOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="genOpen = false">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-full max-w-md shadow-lg">
        <div class="px-4 py-3 border-b border-border flex items-center justify-between"><div class="text-[14px] font-semibold text-foreground">生成盘点任务</div><button class="text-muted-foreground hover:text-foreground border-0 bg-transparent cursor-pointer" @click="genOpen = false"><X :size="16" /></button></div>
        <div class="p-4 space-y-3">
          <div><label class="text-[11px] text-muted-foreground block mb-1">ABC 分类（A 每天 / B 每周 / C 每月抽盘对应库位）</label><select v-model="genAbc" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground"><option value="A">A 类 · 高价值（每天）</option><option value="B">B 类 · 中价值（每周）</option><option value="C">C 类 · 低价值（每月）</option></select></div>
          <div class="text-[12px] text-muted-foreground">按库位 ABC 属性抽取在库库存行生成账面快照，清点后逐行比对。</div>
        </div>
        <div class="px-4 py-3 border-t border-border flex justify-end gap-2"><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="genOpen = false">取消</button><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0 disabled:opacity-50" :disabled="generating" @click="doGenerate">{{ generating ? '生成中...' : '生成' }}</button></div>
      </div>
    </div>

    <!-- 录入实盘 -->
    <div v-if="countOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="countOpen = false">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-full max-w-lg shadow-lg max-h-[85vh] overflow-y-auto">
        <div class="px-4 py-3 border-b border-border flex items-center justify-between"><div class="text-[14px] font-semibold text-foreground flex items-center gap-2"><ScanLine :size="15" class="text-primary" />录入实盘 · {{ countTask?.countNo }}</div><button class="text-muted-foreground hover:text-foreground border-0 bg-transparent cursor-pointer" @click="countOpen = false"><X :size="16" /></button></div>
        <div class="p-4 space-y-3">
          <div class="text-[12px] text-muted-foreground">逐行清点（PDA 扫库位码 + 物料码），全部行提交后系统自动比对差异。</div>
          <div v-for="(inp, idx) in countInputs" :key="inp.itemId" class="border border-border rounded-[var(--radius)] p-3 flex items-center gap-3">
            <div class="flex-1 text-[12px]"><div class="font-mono-tnum text-foreground">{{ itemOf(inp.itemId)?.locationCode }} · {{ itemOf(inp.itemId)?.productCode }}</div><div class="text-[11px] text-muted-foreground">{{ itemOf(inp.itemId)?.productName }} · 账面 {{ itemOf(inp.itemId)?.bookQty }} {{ itemOf(inp.itemId)?.unit }}</div></div>
            <div class="w-28"><label class="text-[11px] text-muted-foreground block mb-1">实盘数量</label><input v-model.number="countInputs[idx].actualQty" type="number" min="0" step="0.01" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground font-mono-tnum" /></div>
          </div>
          <div v-if="countErr" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive flex items-start gap-2"><Ban :size="13" class="mt-0.5 shrink-0" />{{ countErr }}</div>
        </div>
        <div class="px-4 py-3 border-t border-border flex justify-end gap-2"><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="countOpen = false">取消</button><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0 disabled:opacity-50" :disabled="counting" @click="doCount">{{ counting ? '提交中...' : '提交清点' }}</button></div>
      </div>
    </div>

    <!-- 差异确认 -->
    <div v-if="diffOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="diffOpen = false">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-full max-w-lg shadow-lg max-h-[85vh] overflow-y-auto">
        <div class="px-4 py-3 border-b border-border flex items-center justify-between"><div class="text-[14px] font-semibold text-foreground flex items-center gap-2"><AlertTriangle :size="15" class="text-destructive" />差异确认 · {{ diffTask?.countNo }}</div><button class="text-muted-foreground hover:text-foreground border-0 bg-transparent cursor-pointer" @click="diffOpen = false"><X :size="16" /></button></div>
        <div class="p-4 space-y-3">
          <div class="text-[12px] text-muted-foreground">每条差异必选原因并关联单据/操作人，确认后生成库存调整单，当日过账闭环。</div>
          <div v-for="(inp, idx) in diffInputs" :key="inp.itemId" class="border border-border rounded-[var(--radius)] p-3 space-y-2">
            <div class="flex items-center justify-between text-[12px]"><span class="font-mono-tnum text-foreground">{{ itemOf(inp.itemId)?.productCode }} · {{ itemOf(inp.itemId)?.locationCode }}</span><span class="font-mono-tnum" :class="(itemOf(inp.itemId)?.diffQty ?? 0) < 0 ? 'text-destructive' : 'text-amber-600'">差异 {{ itemOf(inp.itemId)?.diffQty }}</span></div>
            <div class="flex gap-2">
              <div class="flex-1"><label class="text-[11px] text-destructive block mb-1">差异原因（必选）</label><select v-model="diffInputs[idx].diffReason" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-destructive/40 bg-background text-[12px] text-foreground"><option value="" disabled>请选择</option><option v-for="r in diffReasons" :key="r.value" :value="r.value">{{ r.label }}</option></select></div>
              <div class="flex-1"><label class="text-[11px] text-muted-foreground block mb-1">关联单据号</label><input v-model="diffInputs[idx].refDocNo" placeholder="如 OUT-xxx / RT-CM-001" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground font-mono-tnum" /></div>
            </div>
          </div>
          <div v-if="diffErr" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive flex items-start gap-2"><Ban :size="13" class="mt-0.5 shrink-0" />{{ diffErr }}</div>
        </div>
        <div class="px-4 py-3 border-t border-border flex justify-end gap-2"><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="diffOpen = false">取消</button><button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-emerald-600 text-white text-[12px] cursor-pointer border-0 disabled:opacity-50" :disabled="diffing" @click="doDiff">{{ diffing ? '确认中...' : '确认并生成调整单' }}</button></div>
      </div>
    </div>
  </div>
</template>