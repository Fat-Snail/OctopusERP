<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { onMounted, ref } from 'vue'
import { getAlerts, appendEvent, closeAlert, getEvents } from '@/api/tracking'
import type { TrackingAlert, TrackingEvent } from '@/api/tracking/types'
import { getLabels } from '@/api/shipping-label'

const labels = ref<any[]>([])
const labelId = ref<number | null>(null)
const events = ref<TrackingEvent[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: events, pageKey: 'wms-tracking-events', tabPath: '/tracking' })
const alerts = ref<TrackingAlert[]>([])
const status = ref('in_transit')
const exceptionType = ref('delay')
const description = ref('')
const error = ref('')

async function loadLabels() {
  try {
    const data = await getLabels()
    labels.value = data.rows
    if (!labelId.value && labels.value.length) {
      labelId.value = labels.value[0].labelId
      await loadEvents()
    }
  } catch (e: any) { error.value = e.message }
}

async function loadEvents() {
  if (!labelId.value) return
  try { events.value = await getEvents(labelId.value) } catch (e: any) { error.value = e.message }
}

async function loadAlerts() {
  try { alerts.value = (await getAlerts('open')).rows } catch (e: any) { error.value = e.message }
}

async function submit() {
  if (!labelId.value) return
  error.value = ''
  try {
    await appendEvent(labelId.value, {
      status: status.value,
      exceptionType: status.value === 'exception' ? exceptionType.value : undefined,
      description: description.value || undefined,
    })
    description.value = ''
    await Promise.all([loadEvents(), loadAlerts()])
  } catch (e: any) { error.value = e.message }
}

async function close(a: TrackingAlert) {
  try {
    await closeAlert(a.alertId, '页面处理完成')
    await loadAlerts()
  } catch (e: any) { error.value = e.message }
}

onMounted(() => { loadLabels(); loadAlerts() })
</script>

<template>
  <div class="p-4 space-y-4">
    <h1 class="text-lg font-semibold">物流轨迹与异常告警</h1>
    <p v-if="error" class="text-destructive text-sm">{{ error }}</p>

    <div class="flex flex-wrap gap-2 items-end rounded-[var(--radius)] border border-border bg-card p-3">
      <label class="text-xs">面单
        <select v-model.number="labelId" @change="loadEvents" class="ml-1 h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-2 text-[12px]">
          <option v-for="l in labels" :key="l.labelId" :value="l.labelId">{{ l.labelNo }} · {{ l.trackingNo }}</option>
        </select>
      </label>
      <label class="text-xs">状态
        <select v-model="status" class="ml-1 h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-2 text-[12px]">
          <option v-for="s in ['picked_up','in_transit','customs_clearance','out_for_delivery','delivered','exception']" :key="s" :value="s">{{ s }}</option>
        </select>
      </label>
      <label v-if="status === 'exception'" class="text-xs">异常类型
        <select v-model="exceptionType" class="ml-1 h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-2 text-[12px]">
          <option v-for="t in ['delay','lost','refused','damage','customs_hold']" :key="t" :value="t">{{ t }}</option>
        </select>
      </label>
      <input v-model="description" placeholder="轨迹说明（可选）" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-2 text-[12px]" />
      <button class="h-[var(--row-h)] rounded-[var(--radius)] bg-primary px-3 text-[12px] text-primary-foreground" @click="submit">采集轨迹</button>
    </div>

          <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
<div class="rounded-[var(--radius)] border border-border bg-card">
      <div class="border-b border-border px-3 py-2 text-sm font-medium">轨迹时间线</div>
      <table class="w-full text-[12px]">
        <thead><tr class="text-left text-muted-foreground">
          <th class="px-3 py-2">时间</th><th class="px-3 py-2">状态</th><th class="px-3 py-2">地点</th><th class="px-3 py-2">说明</th>
        </tr></thead>
        <tbody>
          <tr v-for="e in filteredRows" :key="e.eventId" class="border-t border-border">
            <td class="px-3 py-2">{{ e.eventAt }}</td>
            <td class="px-3 py-2">{{ e.exceptionType ? `exception / ${e.exceptionType}` : e.status }}</td>
            <td class="px-3 py-2">{{ e.location || '—' }}</td>
            <td class="px-3 py-2">{{ e.description || '—' }}</td>
          </tr>
          <tr v-if="!filteredRows.length"><td colspan="4" class="px-3 py-4 text-center text-muted-foreground">暂无轨迹</td></tr>
        </tbody>
      </table>
    </div>

    <div class="rounded-[var(--radius)] border border-border bg-card">
      <div class="border-b border-border px-3 py-2 text-sm font-medium">未关闭告警</div>
      <table class="w-full text-[12px]">
        <thead><tr class="text-left text-muted-foreground">
          <th class="px-3 py-2">运单号</th><th class="px-3 py-2">类型</th><th class="px-3 py-2">级别</th><th class="px-3 py-2">说明</th><th class="px-3 py-2">操作</th>
        </tr></thead>
        <tbody>
          <tr v-for="a in alerts" :key="a.alertId" class="border-t border-border">
            <td class="px-3 py-2">{{ a.trackingNo }}</td>
            <td class="px-3 py-2">{{ a.alertType }}</td>
            <td class="px-3 py-2">{{ a.severity }}</td>
            <td class="px-3 py-2">{{ a.message }}</td>
            <td class="px-3 py-2"><button class="text-primary" @click="close(a)">关闭</button></td>
          </tr>
          <tr v-if="!alerts.length"><td colspan="5" class="px-3 py-4 text-center text-muted-foreground">暂无未关闭告警</td></tr>
        </tbody>
      </table>
    </div>
  </div>
</template>
