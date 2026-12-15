<script setup lang="ts">
import { ref, computed, onMounted } from 'vue'
import { CheckCircle2 } from '@lucide/vue'
import { getFollowUpList, markFollowUpDone } from '@/api/followUp'
import type { FollowUpReminderRow } from '@/api/followUp/types'
import PageHeader from '@/components/app/PageHeader.vue'
import { useCrmPermsStore } from '@/store/modules/crmPerms'

const perms = useCrmPermsStore()
const rows = ref<FollowUpReminderRow[]>([])
const loading = ref(false)
const statusFilter = ref('active')
const assignedFilter = ref('')

async function loadData() {
  loading.value = true
  try {
    const params: { status?: string; assignedTo?: number } = {}
    if (statusFilter.value) params.status = statusFilter.value
    if (assignedFilter.value) params.assignedTo = Number(assignedFilter.value)
    rows.value = await getFollowUpList(params)
  } finally {
    loading.value = false
  }
}

function reset() { statusFilter.value = 'active'; assignedFilter.value = ''; loadData() }

async function handleDone(row: FollowUpReminderRow) {
  if (!confirm(`确认已完成「${row.action}」？将记为下月之前已处理。`)) return
  await markFollowUpDone(row.reminderId)
  await loadData()
}

const currentMonth = computed(() => new Date().toISOString().slice(0, 7))

function isDoneThisMonth(row: FollowUpReminderRow): boolean {
  return row.lastDoneMonth === currentMonth.value
}

onMounted(loadData)
</script>

<template>
  <div>
    <PageHeader title="跟进提醒" :sub="`共 ${rows.length} 条周期性提醒 · 每月23日前主动询问缺货`">
      <template #actions>
        <span class="text-[11px] text-muted-foreground">当前月份 {{ currentMonth }}</span>
      </template>
    </PageHeader>

    <div class="p-5 space-y-3">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] px-3 py-2.5 flex items-center gap-2 flex-wrap">
        <select v-model="statusFilter" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="loadData">
          <option value="">全部状态</option>
          <option value="active">进行中</option>
          <option value="paused">已暂停</option>
        </select>
        <input
          v-model="assignedFilter"
          type="number"
          placeholder="负责人 UserId（如李四=3）"
          class="h-[var(--row-h)] pl-3 pr-3 w-[220px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
          @keyup.enter="loadData"
        />
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" @click="loadData">搜索</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-muted-foreground hover:text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" @click="reset">重置</button>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <table class="w-full text-[12px]">
          <thead>
            <tr class="border-b border-border text-muted-foreground text-left">
              <th class="px-4 py-2.5 font-medium">提醒编号</th>
              <th class="px-4 py-2.5 font-medium">客户</th>
              <th class="px-4 py-2.5 font-medium">SKU 型号</th>
              <th class="px-4 py-2.5 font-medium">每月触发日</th>
              <th class="px-4 py-2.5 font-medium">待办动作</th>
              <th class="px-4 py-2.5 font-medium">负责人</th>
              <th class="px-4 py-2.5 font-medium">本月状态</th>
              <th class="px-4 py-2.5 font-medium text-right">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="row in rows" :key="row.reminderId" class="border-b border-border last:border-0 hover:bg-subtle transition-colors">
              <td class="px-4 py-2.5 font-mono text-[11px] text-muted-foreground">{{ row.reminderCode }}</td>
              <td class="px-4 py-2.5 text-foreground">{{ row.remark ?? `客户#${row.customerId}` }}</td>
              <td class="px-4 py-2.5 font-mono text-[11px] text-foreground">{{ row.skuCode ?? '—' }}</td>
              <td class="px-4 py-2.5 text-foreground">每月 {{ row.dayOfMonth }} 日</td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ row.action }}</td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ row.assignedToName ?? row.assignedTo }}</td>
              <td class="px-4 py-2.5">
                <span v-if="isDoneThisMonth(row)" class="inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-medium bg-status-success-surface text-status-success">本月已完成</span>
                <span v-else class="inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium bg-status-warning-surface text-status-warning">待跟进</span>
              </td>
              <td class="px-4 py-2.5 text-right whitespace-nowrap">
                <button
                  v-if="perms.hasPerm('crm:customer:manage') && !isDoneThisMonth(row)"
                  class="h-7 px-2 rounded-[var(--radius)] border border-input bg-transparent text-[11px] text-foreground hover:bg-subtle cursor-pointer inline-flex items-center gap-1"
                  @click="handleDone(row)"
                >
                  <CheckCircle2 :size="12" />标记完成
                </button>
                <span v-else class="text-[11px] text-muted-foreground">—</span>
              </td>
            </tr>
            <tr v-if="!loading && rows.length === 0">
              <td colspan="8" class="px-4 py-10 text-center text-[12px] text-muted-foreground">暂无周期性提醒</td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
