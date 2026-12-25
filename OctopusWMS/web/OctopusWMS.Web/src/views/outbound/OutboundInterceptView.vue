<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { Ban, CheckCircle2, MapPin, Combine, Split } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getOutboundList, holdOutbound, releaseOutbound, cancelOutbound, changeAddress, mergeOutbound, splitOutbound, getIntercepts } from '@/api/outbound'
import type { OutboundListRow } from '@/api/outbound/types'
import type { OutboundIntercept } from '@/api/outbound'

const rows = ref<OutboundListRow[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows, pageKey: 'wms-outbound-intercept', tabPath: '/outbound-intercept' })
const loading = ref(false)
const errorMsg = ref('')
const statuses = ref('pending,held')
const reason = ref('风控拦截')
const newAddress = ref('')
const selected = ref<number[]>([])
const interceptLog = ref<OutboundIntercept[]>([])

async function loadData() {
  loading.value = true; errorMsg.value = ''
  try {
    const r = await getOutboundList({ pageNum: 1, pageSize: 100, status: (statuses.value || undefined) as any })
    rows.value = (r.rows as any[]).filter(x => x.status === 'pending' || x.status === 'held')
  } catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败'; rows.value = [] }
  finally { loading.value = false }
}
onMounted(loadData)

async function act(fn: () => Promise<unknown>, msg: string) {
  errorMsg.value = ''
  try { await fn(); await loadData() }
  catch (e) { errorMsg.value = msg + '：' + (e instanceof Error ? e.message : '失败') }
}

function toggleSelect(id: number) {
  const i = selected.value.indexOf(id)
  if (i >= 0) selected.value.splice(i, 1)
  else selected.value.push(id)
}

async function showLog(id: number) {
  try { interceptLog.value = (await getIntercepts(id)).rows }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载流水失败' }
}
</script>

<template>
  <div>
    <PageHeader title="出库拦截与合拆单" sub="取消 / 改址 / 拦截 / 合单 / 拆单，全部留流水可追溯">
      <template #actions>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="loadData">刷新</button>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>

    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex flex-wrap items-center gap-2">
        <input v-model="reason" type="text" placeholder="拦截/取消原因" class="h-[var(--row-h)] w-40 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
        <input v-model="newAddress" type="text" placeholder="改址目标" class="h-[var(--row-h)] w-40 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer disabled:opacity-40" :disabled="selected.length < 2" @click="act(() => mergeOutbound(selected), '合单')">
          <Combine :size="12" class="inline mr-1" />合单（选中 {{ selected.length }}）
        </button>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="py-16 text-center text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border"></th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">出库单号</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">平台单号</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">状态</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">拦截</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">收货地址</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="row in filteredRows" :key="row.outboundId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5"><input type="checkbox" :checked="selected.includes(row.outboundId)" @change="toggleSelect(row.outboundId)" /></td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ row.outboundCode }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ (row as any).platformOrderNo || '—' }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ row.status }}</td>
              <td class="px-3 py-2.5 text-[12px]" :class="(row as any).holdStatus === 'held' ? 'text-[var(--danger)]' : 'text-muted-foreground'">{{ (row as any).holdStatus === 'held' ? '已拦截' : '正常' }}</td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ (row as any).shipAddress || '—' }}</td>
              <td class="px-3 py-2.5 text-right">
                <div class="flex justify-end gap-1">
                  <button v-if="(row as any).holdStatus !== 'held'" class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[11px] text-foreground cursor-pointer" @click="act(() => holdOutbound(row.outboundId, reason), '拦截')"><Ban :size="11" class="inline" />拦截</button>
                  <button v-else class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[11px] text-foreground cursor-pointer" @click="act(() => releaseOutbound(row.outboundId), '解除')"><CheckCircle2 :size="11" class="inline" />解除</button>
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[11px] text-foreground cursor-pointer" :disabled="!newAddress" @click="act(() => changeAddress(row.outboundId, newAddress), '改址')"><MapPin :size="11" class="inline" />改址</button>
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[11px] text-foreground cursor-pointer" @click="act(() => splitOutbound(row.outboundId), '拆单')"><Split :size="11" class="inline" />拆单</button>
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[11px] text-foreground cursor-pointer" @click="act(() => cancelOutbound(row.outboundId, reason), '取消')">取消</button>
                  <button class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[11px] text-foreground cursor-pointer" @click="showLog(row.outboundId)">流水</button>
                </div>
              </td>
            </tr>
            <tr v-if="filteredRows.length === 0"><td colspan="7" class="text-center py-12 text-[13px] text-muted-foreground">暂无待处理出库单</td></tr>
          </tbody>
        </table>
      </div>

      <div v-if="interceptLog.length" class="bg-card border border-border rounded-[var(--radius-lg)] p-4">
        <h3 class="text-[13px] font-medium text-foreground mb-2">拦截流水</h3>
        <div v-for="log in interceptLog" :key="log.interceptId" class="text-[12px] text-muted-foreground py-1 border-b border-border last:border-0">
          {{ log.createdAt?.slice(0,19) }} · {{ log.type }} · {{ log.status }} · {{ log.payloadJson }}
        </div>
      </div>
    </div>
  </div>
</template>
