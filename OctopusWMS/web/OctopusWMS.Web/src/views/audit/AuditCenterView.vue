<script setup lang="ts">
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useDynamicLocalCustomFilter } from '@/lib/wmsFilterFields'
import { ref, onMounted } from 'vue'
import { ShieldCheck, BellRing } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import { getAuditEvents, getDomainEvents, closeDomainEvent } from '@/api/audit'
import type { AuditEvent, DomainEvent } from '@/api/audit/types'
import { EVENT_TYPE_LABEL } from '@/api/audit/types'

const tab = ref<'audit' | 'events'>('audit')
const auditRows = ref<AuditEvent[]>([])

const { filteredRows, fields, ...filter } = useDynamicLocalCustomFilter({ rows: auditRows, pageKey: 'wms-audit-auditcenterview', tabPath: '/audit' })
const eventRows = ref<DomainEvent[]>([])
const loading = ref(false)
const errorMsg = ref('')
const userId = ref('')
const operation = ref('')
const eventType = ref('')
const eventStatus = ref('open')

async function loadAudit() {
  loading.value = true
  errorMsg.value = ''
  try {
    const r = await getAuditEvents({ userId: userId.value || undefined, operation: operation.value || undefined })
    auditRows.value = r.rows
  } catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败'; auditRows.value = [] }
  finally { loading.value = false }
}

async function loadEvents() {
  loading.value = true
  errorMsg.value = ''
  try {
    const r = await getDomainEvents({ eventType: eventType.value || undefined, status: eventStatus.value || undefined })
    eventRows.value = r.rows
  } catch (e) { errorMsg.value = e instanceof Error ? e.message : '加载失败'; eventRows.value = [] }
  finally { loading.value = false }
}

async function doClose(ev: DomainEvent) {
  try { await closeDomainEvent(ev.eventId, '看板已处理'); await loadEvents() }
  catch (e) { errorMsg.value = e instanceof Error ? e.message : '关闭失败' }
}

function switchTab(t: 'audit' | 'events') { tab.value = t; t === 'audit' ? loadAudit() : loadEvents() }
onMounted(() => { loadAudit(); loadEvents() })
</script>

<template>
  <div>
    <PageHeader title="审计与告警中心" sub="统一审计检索 + 跨境异常事件闭环">
      <template #actions>
        <div class="flex gap-2">
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border text-[12px] cursor-pointer"
            :class="tab === 'audit' ? 'bg-primary text-primary-foreground border-primary' : 'bg-card text-foreground border-border'"
            @click="switchTab('audit')">
            <ShieldCheck :size="13" class="inline mr-1" />审计日志
          </button>
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border text-[12px] cursor-pointer"
            :class="tab === 'events' ? 'bg-primary text-primary-foreground border-primary' : 'bg-card text-foreground border-border'"
            @click="switchTab('events')">
            <BellRing :size="13" class="inline mr-1" />异常事件
          </button>
        </div>
      </template>
    </PageHeader>
    <div class="px-5 pt-3">
      <CustomFilterBar :filter="filter" :fields="fields" :count-matches="filter.countMatches" />
    </div>

    <div class="p-5 space-y-4">
      <div v-if="errorMsg" class="rounded-[var(--radius)] border border-destructive/40 bg-destructive/10 px-3 py-2 text-[12px] text-destructive">{{ errorMsg }}</div>

      <template v-if="tab === 'audit'">
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex flex-wrap gap-2">
          <input v-model="userId" type="text" placeholder="用户" class="h-[var(--row-h)] w-32 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" @keyup.enter="loadAudit" />
          <input v-model="operation" type="text" placeholder="操作" class="h-[var(--row-h)] w-40 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" @keyup.enter="loadAudit" />
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="loadAudit">搜索</button>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div v-if="loading" class="py-16 text-center text-[13px] text-muted-foreground">加载中...</div>
          <table v-else class="w-full border-collapse">
            <thead><tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">时间</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">用户</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">路径</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">状态</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">耗时</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">TraceId</th>
            </tr></thead>
            <tbody>
              <tr v-for="row in filteredRows" :key="row.eventId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ row.occurredAt?.slice(0, 19) }}</td>
                <td class="px-3 py-2.5 text-[12px] text-foreground">{{ row.userId }}</td>
                <td class="px-3 py-2.5 text-[12px] text-foreground">{{ row.operation }}</td>
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ row.method }} {{ row.path }}</td>
                <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum" :class="row.status >= 400 ? 'text-[var(--danger)]' : 'text-foreground'">{{ row.status }}</td>
                <td class="px-3 py-2.5 text-right text-[12px] font-mono-tnum text-muted-foreground">{{ row.costMs }}ms</td>
                <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-muted-foreground">{{ row.traceId || '—' }}</td>
              </tr>
              <tr v-if="filteredRows.length === 0"><td colspan="7" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
            </tbody>
          </table>
        </div>
      </template>

      <template v-else>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-3 flex flex-wrap gap-2">
          <select v-model="eventType" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground" @change="loadEvents">
            <option value="">全部事件</option>
            <option v-for="(label, key) in EVENT_TYPE_LABEL" :key="key" :value="key">{{ label }}</option>
          </select>
          <select v-model="eventStatus" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground" @change="loadEvents">
            <option value="">全部状态</option>
            <option value="open">待处理</option>
            <option value="notified">已通知</option>
            <option value="closed">已关闭</option>
          </select>
          <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] cursor-pointer border-0" @click="loadEvents">搜索</button>
        </div>
        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div v-if="loading" class="py-16 text-center text-[13px] text-muted-foreground">加载中...</div>
          <table v-else class="w-full border-collapse">
            <thead><tr class="bg-[var(--subtle)]">
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">事件类型</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">业务单号</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">级别</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">状态</th>
              <th class="text-left text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">时间</th>
              <th class="text-right text-[11px] text-muted-foreground px-3 py-2.5 font-medium border-b border-border">操作</th>
            </tr></thead>
            <tbody>
              <tr v-for="ev in eventRows" :key="ev.eventId" class="border-b border-border last:border-0 hover:bg-[var(--subtle)]">
                <td class="px-3 py-2.5 text-[12px] text-foreground">{{ EVENT_TYPE_LABEL[ev.eventType] || ev.eventType }}</td>
                <td class="px-3 py-2.5 text-[12px] font-mono-tnum text-foreground">{{ ev.refNo }}</td>
                <td class="px-3 py-2.5 text-[12px]" :class="ev.severity === 'critical' ? 'text-[var(--danger)]' : 'text-[var(--warning)]'">{{ ev.severity }}</td>
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ ev.status }}</td>
                <td class="px-3 py-2.5 text-[12px] text-muted-foreground">{{ ev.createdAt?.slice(0, 19) }}</td>
                <td class="px-3 py-2.5 text-right">
                  <button v-if="ev.status !== 'closed'" class="px-2 py-1 rounded-[var(--radius)] border border-border bg-card text-[12px] text-foreground cursor-pointer hover:border-primary/40" @click="doClose(ev)">关闭</button>
                  <span v-else class="text-[12px] text-muted-foreground">已关闭</span>
                </td>
              </tr>
              <tr v-if="eventRows.length === 0"><td colspan="6" class="text-center py-12 text-[13px] text-muted-foreground">暂无数据</td></tr>
            </tbody>
          </table>
        </div>
      </template>
    </div>
  </div>
</template>
