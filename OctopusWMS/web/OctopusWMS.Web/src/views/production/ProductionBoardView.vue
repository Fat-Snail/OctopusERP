<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { RefreshCw, AlertTriangle, PackageCheck, Boxes, Truck, Undo2, ClipboardList, ArrowRight } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getProductionBoard } from '@/api/production'
import type { ProductionBoard, KittingBoardRow } from '@/api/production'

const board = ref<ProductionBoard | null>(null)
const loading = ref(false)
const errorMsg = ref('')

async function load() {
  loading.value = true; errorMsg.value = ''
  try { board.value = await getProductionBoard() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(load)

const stepIcons = [PackageCheck, Boxes, Truck, Undo2, ClipboardList]
function lightClass(light: KittingBoardRow['light']) {
  return light === 'green' ? 'bg-emerald-500' : light === 'yellow' ? 'bg-amber-500' : 'bg-red-500'
}
function lightText(light: KittingBoardRow['light']) {
  return light === 'green' ? '齐套可配料' : light === 'yellow' ? '部分齐套' : '缺料'
}
function severityClass(sev: string) {
  return sev === 'high'
    ? 'border-destructive/40 bg-destructive/10 text-destructive'
    : 'border-amber-500/40 bg-amber-500/10 text-amber-600'
}
function fmtQty(n: number) { return Number.isInteger(n) ? String(n) : n.toFixed(2) }
</script>

<template>
  <div>
    <PageHeader title="生产仓看板" sub="仓库主管蔡明 · 五大环节一屏总览，用系统指令驱动实物移动，用扫码锁定账物一致">
      <template #actions>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="load">
          <RefreshCw :size="12" class="inline mr-1" :class="loading && 'animate-spin'" />刷新
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>
      <div v-if="loading && !board" class="py-16 text-center text-[13px] text-muted-foreground">加载中...</div>

      <template v-if="board">
        <!-- 五大环节总览 -->
        <div class="grid grid-cols-2 md:grid-cols-5 gap-3">
          <div v-for="(s, i) in board.steps" :key="s.step" class="bg-card border border-border rounded-[var(--radius-lg)] p-3.5">
            <div class="flex items-center gap-2 text-muted-foreground">
              <component :is="stepIcons[i]" :size="15" />
              <span class="text-[11px] font-medium">环节 {{ s.step }}</span>
            </div>
            <div class="text-[13px] font-semibold text-foreground mt-1.5 leading-snug">{{ s.title }}</div>
            <div class="flex items-end gap-3 mt-2">
              <div><div class="text-[20px] font-semibold font-mono-tnum text-primary leading-none">{{ s.pending }}</div><div class="text-[10px] text-muted-foreground mt-0.5">待办</div></div>
              <div><div class="text-[20px] font-semibold font-mono-tnum text-emerald-600 leading-none">{{ s.doneToday }}</div><div class="text-[10px] text-muted-foreground mt-0.5">今日完成</div></div>
            </div>
          </div>
        </div>

        <!-- 异常高亮 -->
        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div class="px-4 py-2.5 border-b border-border flex items-center gap-2">
            <AlertTriangle :size="14" class="text-destructive" />
            <span class="text-[13px] font-semibold text-foreground">异常与待处理</span>
            <span class="text-[11px] text-muted-foreground">{{ board.exceptions.length }} 项</span>
          </div>
          <div class="p-3 grid grid-cols-1 md:grid-cols-2 gap-2">
            <div v-for="(ex, i) in board.exceptions" :key="i" :class="['rounded-[var(--radius)] border px-3 py-2 text-[12px] flex items-start gap-2', severityClass(ex.severity)]">
              <AlertTriangle :size="13" class="mt-0.5 shrink-0" />
              <div class="min-w-0"><div>{{ ex.message }}</div><div v-if="ex.refNo" class="text-[10.5px] opacity-70 font-mono-tnum mt-0.5">{{ ex.refNo }}</div></div>
            </div>
            <div v-if="board.exceptions.length === 0" class="text-[12px] text-muted-foreground px-2 py-3">暂无异常，各环节运转正常</div>
          </div>
        </div>

        <div class="grid grid-cols-1 lg:grid-cols-2 gap-4">
          <!-- 齐套看板 -->
          <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
            <div class="px-4 py-2.5 border-b border-border flex items-center gap-2">
              <Boxes :size="14" class="text-primary" /><span class="text-[13px] font-semibold text-foreground">齐套看板（MES 计划 → BOM 展开）</span>
            </div>
            <table class="w-full border-collapse">
              <thead><tr class="bg-[var(--subtle)]">
                <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">工单 / 成品</th>
                <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">计划量</th>
                <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">齐套率</th>
                <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">状态</th>
              </tr></thead>
              <tbody>
                <tr v-for="row in board.kitting.rows" :key="row.workOrderCode" class="border-b border-border last:border-0">
                  <td class="px-3 py-2.5 text-[12px]"><div class="font-mono-tnum text-foreground">{{ row.workOrderCode }}</div><div class="text-muted-foreground text-[11px]">{{ row.productName }}</div></td>
                  <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ fmtQty(row.plannedQty) }}</td>
                  <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-foreground">{{ (row.kittingRate * 100).toFixed(0) }}%</td>
                  <td class="px-3 py-2.5 text-[12px]"><span class="inline-flex items-center gap-1.5"><span :class="['w-2 h-2 rounded-full', lightClass(row.light)]"></span><span class="text-muted-foreground">{{ lightText(row.light) }}</span></span><div v-if="row.latestWave" class="text-[10.5px] text-muted-foreground font-mono-tnum mt-0.5">{{ row.latestWave.waveNo }} · {{ row.latestWave.status }}</div></td>
                </tr>
              </tbody>
            </table>
          </div>

          <!-- 线边存量 -->
          <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
            <div class="px-4 py-2.5 border-b border-border flex items-center gap-2">
              <Truck :size="14" class="text-primary" /><span class="text-[13px] font-semibold text-foreground">线边仓存量（min/max 触发）</span>
            </div>
            <table class="w-full border-collapse">
              <thead><tr class="bg-[var(--subtle)]">
                <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">工位 / 物料</th>
                <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">现存</th>
                <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">触发线</th>
                <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">补料</th>
              </tr></thead>
              <tbody>
                <tr v-for="r in board.lineSide.rows" :key="r.ruleId" class="border-b border-border last:border-0">
                  <td class="px-3 py-2.5 text-[12px]"><div class="font-mono-tnum text-foreground">{{ r.locationCode }}</div><div class="text-muted-foreground text-[11px]">{{ r.materialCode }}</div></td>
                  <td :class="['px-3 py-2.5 text-right text-[12px] font-mono-tnum', r.belowMin ? 'text-destructive font-semibold' : 'text-foreground']">{{ fmtQty(r.currentQty) }}</td>
                  <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-muted-foreground">{{ fmtQty(r.minQty) }}</td>
                  <td class="px-3 py-2.5 text-[12px]"><span v-if="r.pendingJit" class="text-primary font-mono-tnum text-[11px]">{{ r.pendingJit.jitNo }} · {{ fmtQty(r.pendingJit.quantity) }}</span><span v-else-if="r.belowMin" class="text-destructive text-[11px]">待触发</span><span v-else class="text-muted-foreground text-[11px]">正常</span></td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>

        <!-- 最近流水 -->
        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div class="px-4 py-2.5 border-b border-border flex items-center gap-2">
            <ArrowRight :size="14" class="text-primary" /><span class="text-[13px] font-semibold text-foreground">最近生产仓流水（扫码动作背后的账）</span>
          </div>
          <table class="w-full border-collapse">
            <thead><tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">类型</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">单据</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">物料</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">变动</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">结存</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2 font-medium border-b border-border">备注</th>
            </tr></thead>
            <tbody>
              <tr v-for="m in board.recentMovements" :key="m.ledgerId" class="border-b border-border last:border-0">
                <td class="px-3 py-2 text-[11px] font-mono-tnum text-muted-foreground">{{ m.refType }}</td>
                <td class="px-3 py-2 text-[11px] font-mono-tnum text-foreground">{{ m.refNo }}</td>
                <td class="px-3 py-2 text-[12px] text-foreground">{{ m.productName }}</td>
                <td :class="['px-3 py-2 text-right text-[12px] font-mono-tnum', m.quantity >= 0 ? 'text-emerald-600' : 'text-destructive']">{{ m.quantity >= 0 ? '+' : '' }}{{ fmtQty(m.quantity) }}</td>
                <td class="px-3 py-2 text-right text-[12px] font-mono-tnum text-muted-foreground">{{ fmtQty(m.balanceAfter) }}</td>
                <td class="px-3 py-2 text-[11px] text-muted-foreground">{{ m.remark }}</td>
              </tr>
              <tr v-if="board.recentMovements.length === 0"><td colspan="6" class="text-center py-8 text-[12px] text-muted-foreground">暂无流水</td></tr>
            </tbody>
          </table>
        </div>
      </template>
    </div>
  </div>
</template>