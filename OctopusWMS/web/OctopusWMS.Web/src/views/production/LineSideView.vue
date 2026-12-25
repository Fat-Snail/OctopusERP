<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { Truck, ScanLine, X, Ban, RefreshCw, Zap } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { listLineSideRules, listJit, checkLineSideTriggers, deliverJit, cancelJit } from '@/api/production'
import type { LineSideRuleRow, JitReplenishment } from '@/api/production'

const rules = ref<LineSideRuleRow[]>([])
const jits = ref<JitReplenishment[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: jits, pageKey: 'wms-production-linesideview', tabPath: '/line-side' })
const loading = ref(false)
const errorMsg = ref('')
const infoMsg = ref('')

async function load() {
  loading.value = true; errorMsg.value = ''
  try {
    const [r, j] = await Promise.all([listLineSideRules(), listJit()])
    rules.value = r.rows; jits.value = j.rows
  } catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(load)

async function doCheck() {
  try {
    const r = await checkLineSideTriggers()
    infoMsg.value = r.created.length > 0 ? `已触发 ${r.created.length} 张 JIT 补料工单` : '无新增触发（在途工单不重复生成）'
    await load()
  } catch (e) { errorMsg.value = e instanceof Error ? e.message : '触发检查失败' }
}
async function doCancel(j: JitReplenishment) {
  try { await cancelJit(j.jitId); await load() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '取消失败' }
}

const deliverOpen = ref(false); const deliverJitRow = ref<JitReplenishment | null>(null)
const locCode = ref(''); const matCode = ref(''); const deliverErr = ref(''); const delivering = ref(false)
function openDeliver(j: JitReplenishment) { deliverJitRow.value = j; locCode.value = ''; matCode.value = ''; deliverErr.value = ''; deliverOpen.value = true }
async function doDeliver() {
  if (!deliverJitRow.value) return
  delivering.value = true; deliverErr.value = ''
  try { await deliverJit(deliverJitRow.value.jitId, locCode.value.trim(), matCode.value.trim()); deliverOpen.value = false; await load() }
  catch (e) { deliverErr.value = e instanceof Error ? e.message : '配送失败' }
  finally { delivering.value = false }
}
const triggerLabel: Record<string, string> = { two_bin: '双箱法', kanban: '电子看板', min_max: 'min/max', manual: '手动' }
const statusLabel: Record<string, string> = { pending: '待配送', done: '已配送', cancelled: '已取消' }
</script>

<template>
  <div>
    <PageHeader title="线边补料" sub="工位 min/max 双箱法 / 电子看板触发 JIT 补料 · 扫线边库位码 + 物料码，主库扣减线边增加">
      <template #actions>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-primary/40 bg-card text-[12px] text-primary cursor-pointer" @click="doCheck"><Zap :size="12" class="inline mr-1" />检查触发</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="load"><RefreshCw :size="12" class="inline mr-1" :class="loading && 'animate-spin'" />刷新</button>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>
    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>
      <div v-if="infoMsg" class="rounded-[var(--radius)] border border-primary/40 bg-primary-soft px-3 py-2 text-[12px] text-primary-soft-fg">{{ infoMsg }}</div>

      <!-- 线边规则看板 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="px-4 py-2.5 border-b border-border flex items-center gap-2"><Truck :size="14" class="text-primary" /><span class="text-[13px] font-semibold text-foreground">线边存量规则</span><span class="text-[11px] text-muted-foreground">低于触发线自动生成 JIT</span></div>
        <table class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">工位 / 物料</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">触发方式</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">现存</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">min / max</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">在途补料</th>
          </tr></thead>
          <tbody>
            <tr v-for="r in rules" :key="r.ruleId" class="border-b border-border last:border-0">
              <td class="px-3 py-2.5 text-[12px]"><div class="font-mono-tnum text-foreground">{{ r.locationCode }}</div><div class="text-muted-foreground text-[11px]">{{ r.materialCode }} · {{ r.materialName }}</div></td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ triggerLabel[r.triggerMode] ?? r.triggerMode }}</td>
              <td :class="['px-3 py-2.5 text-right text-[12px] font-mono-tnum', r.belowMin ? 'text-destructive font-semibold' : 'text-foreground']">{{ r.currentQty }}</td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-muted-foreground">{{ r.minQty }} / {{ r.maxQty }}</td>
              <td class="px-3 py-2.5 text-[12px]"><span v-if="r.pendingJit" class="text-primary font-mono-tnum text-[11px]">{{ r.pendingJit.jitNo }} · {{ r.pendingJit.quantity }}</span><span v-else-if="r.belowMin" class="text-destructive text-[11px]">待触发</span><span v-else class="text-muted-foreground text-[11px]">—</span></td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- JIT 工单 -->
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div class="px-4 py-2.5 border-b border-border flex items-center gap-2"><ScanLine :size="14" class="text-primary" /><span class="text-[13px] font-semibold text-foreground">JIT 补料工单</span></div>
        <table class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">工单号</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">物料</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">数量</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">触发</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">状态</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="j in filteredRows" :key="j.jitId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ j.jitNo }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ j.materialName }} <span class="text-muted-foreground">{{ j.materialCode }}</span></td>
              <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ j.quantity }} {{ j.unit }}</td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ triggerLabel[j.triggerType] ?? j.triggerType }}</td>
              <td class="px-3 py-2.5 text-[12px]"><span :class="j.status === 'done' ? 'text-emerald-600' : j.status === 'pending' ? 'text-primary' : 'text-muted-foreground'">{{ statusLabel[j.status] ?? j.status }}</span></td>
              <td class="px-3 py-2.5 text-right">
                <div v-if="j.status === 'pending'" class="flex justify-end gap-1">
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-primary/40 bg-card text-[11px] text-primary cursor-pointer" @click="openDeliver(j)"><ScanLine :size="11" class="inline mr-0.5" />扫码配送</button>
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[11px] text-muted-foreground cursor-pointer" @click="doCancel(j)"><Ban :size="11" class="inline" /></button>
                </div>
                <span v-else class="text-[12px] text-muted-foreground">—</span>
              </td>
            </tr>
            <tr v-if="jits.length === 0"><td colspan="6" class="text-center py-12 text-[13px] text-muted-foreground">暂无补料工单</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- 配送对话框 -->
    <div v-if="deliverOpen" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" @click.self="deliverOpen = false">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-full max-w-md shadow-lg">
        <div class="px-4 py-3 border-b border-border flex items-center justify-between">
          <div class="text-[14px] font-semibold text-foreground flex items-center gap-2"><ScanLine :size="15" class="text-primary" />配送 · {{ deliverJitRow?.jitNo }}</div>
          <button class="text-muted-foreground hover:text-foreground border-0 bg-transparent cursor-pointer" @click="deliverOpen = false"><X :size="16" /></button>
        </div>
        <div class="p-4 space-y-3">
          <div class="text-[12px] text-muted-foreground">应配送 <span class="text-foreground">{{ deliverJitRow?.materialName }}</span> {{ deliverJitRow?.quantity }} {{ deliverJitRow?.unit }}。扫线边库位码 + 物料码，系统同步扣主库、增线边。</div>
          <div>
            <label class="text-[11px] text-muted-foreground block mb-1">① 扫线边库位码</label>
            <input v-model="locCode" placeholder="如 LS-01" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground font-mono-tnum" />
          </div>
          <div>
            <label class="text-[11px] text-muted-foreground block mb-1">② 扫物料码</label>
            <input v-model="matCode" :placeholder="deliverJitRow?.materialCode" class="w-full h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground font-mono-tnum" />
          </div>
          <div v-if="deliverErr" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive flex items-start gap-2"><Ban :size="13" class="mt-0.5 shrink-0" />{{ deliverErr }}</div>
        </div>
        <div class="px-4 py-3 border-t border-border flex justify-end gap-2">
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="deliverOpen = false">取消</button>
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0 disabled:opacity-50" :disabled="delivering || !locCode || !matCode" @click="doDeliver">{{ delivering ? '配送中...' : '确认配送' }}</button>
        </div>
      </div>
    </div>
  </div>
</template>