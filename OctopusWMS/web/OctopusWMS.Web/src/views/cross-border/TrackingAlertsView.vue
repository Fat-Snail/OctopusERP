<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getTrackingAlerts, closeTrackingAlert } from '@/api/cross-border'
import type { TrackingAlert } from '@/api/cross-border/types'
import { ALERT_TYPE_LABEL } from '@/api/cross-border/types'

const rows = ref<TrackingAlert[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: rows, pageKey: 'wms-cross-border-trackingalertsview', tabPath: '/tracking/alerts' })
const status = ref('open')
const loading = ref(false)
const errorMsg = ref('')
const detail = ref<TrackingAlert | null>(null)

async function load() {
  loading.value = true; errorMsg.value = ''
  try { rows.value = await getTrackingAlerts(status.value || undefined) }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败' }
  finally { loading.value = false }
}
onMounted(load)

async function close(row: TrackingAlert) {
  const note = window.prompt('关闭原因（可选）', '') ?? undefined
  try { await closeTrackingAlert(row.alertId, note); detail.value = null; await load() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '关闭失败' }
}
</script>

<template>
  <div>
    <PageHeader title="轨迹异常告警" sub="延误 / 丢件 / 拒收 / 破损 / 海关扣留，闭环处理">
      <template #actions>
        <select v-model="status" class="h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" @change="load">
          <option value="open">未关闭</option><option value="closed">已关闭</option><option value="">全部</option>
        </select>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="load">刷新</button>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>
    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <div v-if="loading" class="py-16 text-center text-[13px] text-muted-foreground">加载中...</div>
        <table v-else class="w-full border-collapse">
          <thead><tr class="bg-[var(--subtle)]">
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">告警ID</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">运单号</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">类型</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">级别</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">说明</th>
            <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">状态</th>
            <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
          </tr></thead>
          <tbody>
            <tr v-for="r in filteredRows" :key="r.alertId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ r.alertId }}</td>
              <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ r.trackingNo }}</td>
              <td class="px-3 py-2.5 text-[12px] text-foreground">{{ ALERT_TYPE_LABEL[r.alertType] || r.alertType }}</td>
              <td class="px-3 py-2.5 text-[12px]" :class="r.severity === 'critical' ? 'text-[var(--destructive)]' : 'text-[var(--warning)]'">{{ r.severity === 'critical' ? '严重' : '警告' }}</td>
              <td class="px-3 py-2.5 text-[12px] text-muted-foreground max-w-[280px] truncate">{{ r.message }}</td>
              <td class="px-3 py-2.5 text-[12px]" :class="r.status === 'open' ? 'text-[var(--warning)]' : 'text-[var(--success)]'">{{ r.status === 'open' ? '未关闭' : '已关闭' }}</td>
              <td class="px-3 py-2.5 text-right">
                <button v-if="r.status === 'open'" class="text-[12px] text-primary cursor-pointer border-0 bg-transparent" @click="detail = r">处理</button>
                <span v-else class="text-[12px] text-muted-foreground">—</span>
              </td>
            </tr>
            <tr v-if="filteredRows.length === 0"><td colspan="7" class="text-center py-12 text-[13px] text-muted-foreground">暂无告警</td></tr>
          </tbody>
        </table>
      </div>
    </div>

    <div v-if="detail" class="fixed inset-0 bg-black/40 flex items-center justify-center z-50" @click.self="detail = null">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-[440px] p-5 space-y-3">
        <h2 class="text-[15px] font-medium text-foreground">处理告警 #{{ detail.alertId }}</h2>
        <div class="text-[13px] text-foreground">{{ detail.message }}</div>
        <div class="text-[12px] text-muted-foreground">运单 {{ detail.trackingNo }} · {{ ALERT_TYPE_LABEL[detail.alertType] || detail.alertType }}</div>
        <div class="flex justify-end gap-2 pt-2">
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer" @click="detail = null">取消</button>
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="close(detail)">确认关闭</button>
        </div>
      </div>
    </div>
  </div>
</template>
