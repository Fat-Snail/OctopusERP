<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { ScanLine, X, Ban } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { listPutaways, scanPutaway, cancelPutaway } from '@/api/production'
import type { PutawayTask } from '@/api/production'

const rows = ref<PutawayTask[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-production-putawayview', tabPath: '/putaway' })
const loading = ref(false)
const errorMsg = ref('')

async function load() {
  loading.value = true; errorMsg.value = ''
  try { rows.value = (await listPutaways()).rows }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(load)

// 扫码上架对话框
const scanOpen = ref(false)
const scanTask = ref<PutawayTask | null>(null)
const locCode = ref('')
const prodCode = ref('')
const scanErr = ref('')
const scanning = ref(false)
function openScan(t: PutawayTask) {
  scanTask.value = t; locCode.value = ''; prodCode.value = ''; scanErr.value = ''; scanOpen.value = true
}
async function doScan() {
  if (!scanTask.value) return
  scanning.value = true; scanErr.value = ''
  try {
    await scanPutaway(scanTask.value.putawayId, locCode.value.trim(), prodCode.value.trim())
    scanOpen.value = false; await load()
  } catch (e) { scanErr.value = e instanceof Error ? e.message : '上架失败' }
  finally { scanning.value = false }
}
async function doCancel(t: PutawayTask) {
  try { await cancelPutaway(t.putawayId); await load() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '取消失败' }
}
const sourceLabel: Record<string, string> = { qc: '质检放行', return: '退料回库', remnant: '余料回库', manual: '手动' }
const statusLabel: Record<string, string> = { pending: '待上架', done: '已上架', cancelled: '已取消' }
</script>

<template>
  <div>
    <PageHeader title="上架作业" sub="先扫库位码再扫物料码 · 扫错库位终端报警拦截 · 货与位绑定后才转在库可用" />
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>
    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="py-16 text-center text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">任务号</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">物料</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">来源</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">数量</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">推荐库位</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">状态</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="t in filteredRows" :key="t.putawayId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ t.taskNo }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ t.productName }} <span class="text-muted-foreground">{{ t.productCode }}</span></td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ sourceLabel[t.sourceType] ?? t.sourceType }}<span v-if="t.sourceRefNo" class="font-mono-tnum text-[11px]"> · {{ t.sourceRefNo }}</span></td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ t.quantity }} {{ t.unit }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">#{{ t.recommendedLocationId }}</td>
              <td class="px-3 py-2.5 text-[12px]"><span :class="t.status === 'done' ? 'text-emerald-600' : t.status === 'pending' ? 'text-primary' : 'text-muted-foreground'">{{ statusLabel[t.status] ?? t.status }}</span></td>
              <td class="px-3 py-2.5 text-right">
                <div v-if="t.status === 'pending'" class="flex justify-end gap-1">
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-primary/40 bg-card text-[11px] text-primary cursor-pointer" @click="openScan(t)"><ScanLine :size="11" class="inline mr-0.5" />扫码上架</button>
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[11px] text-muted-foreground cursor-pointer" @click="doCancel(t)"><Ban :size="11" class="inline" /></button>
                </div>
                <span v-else class="text-[12px] text-muted-foreground">—</span>
              </td>
            </tr>
            <tr v-if="rows.length === 0"><td colspan="7" class="text-center py-12 text-[13px] text-muted-foreground">暂无上架任务</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- 扫码对话框 -->
    <div v-if="scanOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="scanOpen = false">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-full max-w-md shadow-lg">
        <div class="px-4 py-3 border-b border-border flex items-center justify-between">
          <div class="text-[14px] font-semibold text-foreground flex items-center gap-2"><ScanLine :size="15" class="text-primary" />PDA 扫码上架</div>
          <button class="text-muted-foreground hover:text-foreground border-0 bg-transparent cursor-pointer" @click="scanOpen = false"><X :size="16" /></button>
        </div>
        <div class="p-4 space-y-3">
          <div class="text-[12px] text-muted-foreground">任务 <span class="font-mono-tnum text-foreground">{{ scanTask?.taskNo }}</span> · 应上架 <span class="text-foreground">{{ scanTask?.productName }}</span> {{ scanTask?.quantity }} {{ scanTask?.unit }}，推荐库位 #{{ scanTask?.recommendedLocationId }}</div>
          <div>
            <label class="text-[11px] text-muted-foreground block mb-1">① 扫库位码</label>
            <input v-model="locCode" placeholder="如 A-01-03" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground font-mono-tnum" />
          </div>
          <div>
            <label class="text-[11px] text-muted-foreground block mb-1">② 扫物料码</label>
            <input v-model="prodCode" :placeholder="scanTask?.productCode" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground font-mono-tnum" />
          </div>
          <div v-if="scanErr" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive flex items-start gap-2"><Ban :size="13" class="mt-0.5 shrink-0" />{{ scanErr }}</div>
        </div>
        <div class="px-4 py-3 border-t border-border flex justify-end gap-2">
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="scanOpen = false">取消</button>
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0 disabled:opacity-50" :disabled="scanning || !locCode || !prodCode" @click="doScan">{{ scanning ? '校验中...' : '确认上架' }}</button>
        </div>
      </div>
    </div>
  </div>
</template>