<script setup lang="ts">
import { ref, computed, onMounted, onActivated } from 'vue'
import { CheckCircle2, Plus, Pencil, Trash2 } from '@lucide/vue'
import {
  getFollowUpList,
  getFollowUpDue,
  createFollowUp,
  updateFollowUp,
  deleteFollowUp,
  markFollowUpDone,
} from '@/api/followUp'
import type { FollowUpReminderView, FollowUpUpsert } from '@/api/followUp/types'
import { getCustomerList } from '@/api/customer'
import type { CustomerListRow } from '@/api/customer/types'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useCustomFilter } from '@/composables/useCustomFilter'
import { REMINDER_FIELDS } from '@/lib/crmFilterFields'
import type { FilterGroup } from '@/lib/filterRules'
import { useCrmPermsStore } from '@/store/modules/crmPerms'

const perms = useCrmPermsStore()
const rows = ref<FollowUpReminderView[]>([])
const loading = ref(false)
const statusFilter = ref('active')
const assignedFilter = ref('')
const customers = ref<CustomerListRow[]>([])

// 弹窗状态
const showDialog = ref(false)
const editingId = ref<number | null>(null)
const form = ref<FollowUpUpsert>({
  customerId: null,
  skuCode: null,
  dayOfMonth: 23,
  action: '',
  assignedTo: null,
  status: 'active',
  remark: null,
})
const saving = ref(false)

async function loadCustomers() {
  try {
    const res = await getCustomerList({ pageNum: 1, pageSize: 500 })
    customers.value = res.rows
  } catch {
    customers.value = []
  }
}

async function loadData() {
  loading.value = true
  try {
    const params: { status?: string; assignedTo?: number; rules?: string } = {}
    if (statusFilter.value) params.status = statusFilter.value
    if (assignedFilter.value) params.assignedTo = Number(assignedFilter.value)
    params.rules = cf.rulesParam.value
    rows.value = await getFollowUpList(params)
  } finally {
    loading.value = false
  }
}

const cf = useCustomFilter({
  pageKey: 'crm-followup-reminder',
  tabPath: '/follow-up',
  onChanged: () => { void loadData() },
})

async function countMatches(group: FilterGroup): Promise<number> {
  const params: { status?: string; assignedTo?: number; rules?: string } = {
    rules: group.rules.length ? JSON.stringify(group) : undefined,
  }
  if (statusFilter.value) params.status = statusFilter.value
  if (assignedFilter.value) params.assignedTo = Number(assignedFilter.value)
  return (await getFollowUpList(params)).length
}

function reset() { statusFilter.value = 'active'; assignedFilter.value = ''; cf.reset() }

async function handleDone(view: FollowUpReminderView) {
  const r = view.reminder
  if (!confirm(`确认已完成「${r.action}」？将记为下月之前已处理。`)) return
  await markFollowUpDone(r.reminderId)
  await loadData()
}

function openCreate() {
  editingId.value = null
  form.value = {
    customerId: customers.value[0]?.customerId ?? null,
    skuCode: null,
    dayOfMonth: 23,
    action: '',
    assignedTo: null,
    status: 'active',
    remark: null,
  }
  showDialog.value = true
}

function openEdit(view: FollowUpReminderView) {
  const r = view.reminder
  editingId.value = r.reminderId
  form.value = {
    customerId: r.customerId,
    skuCode: r.skuCode,
    dayOfMonth: r.dayOfMonth,
    action: r.action,
    assignedTo: r.assignedTo,
    status: r.status,
    remark: r.remark,
  }
  showDialog.value = true
}

async function saveForm() {
  if (!form.value.action?.trim()) { alert('请填写待办动作'); return }
  if (!form.value.customerId) { alert('请选择客户'); return }
  saving.value = true
  try {
    if (editingId.value) await updateFollowUp(editingId.value, form.value)
    else await createFollowUp(form.value)
    showDialog.value = false
    await loadData()
  } finally {
    saving.value = false
  }
}

async function handleDelete(view: FollowUpReminderView) {
  if (!confirm(`确认删除提醒「${view.reminder.action}」？`)) return
  await deleteFollowUp(view.reminder.reminderId)
  await loadData()
}

async function refreshDue() {
  const due = await getFollowUpDue()
  const dueIds = new Set(due.map(v => v.reminder.reminderId))
  rows.value = rows.value.filter(v => dueIds.has(v.reminder.reminderId))
}

const currentMonth = computed(() => new Date().toISOString().slice(0, 7))
const overdueCount = computed(() => rows.value.filter(v => v.dueState === 'overdue').length)

const dueStateLabel: Record<string, string> = {
  done: '本月已完成',
  overdue: '已逾期',
  due_today: '今日到期',
  upcoming: '未到期',
  paused: '已暂停',
}

onMounted(() => { loadCustomers(); loadData() })
onActivated(() => { cf.refreshViews(); void loadData() })
</script>

<template>
  <div>
    <PageHeader title="跟进提醒" :sub="`共 ${rows.length} 条周期性提醒 · ${overdueCount} 条逾期 · 每月23日前主动询问缺货`">
      <template #actions>
        <button
          v-if="perms.hasPerm('crm:customer:manage')"
          class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input bg-primary text-primary-foreground text-[12px] hover:opacity-90 cursor-pointer inline-flex items-center gap-1"
          @click="openCreate"
        >
          <Plus :size="13" />新建提醒
        </button>
        <span class="text-[11px] text-muted-foreground">当前月份 {{ currentMonth }}</span>
      </template>
    </PageHeader>

    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="cf" :fields="REMINDER_FIELDS" :count-matches="countMatches" />

      <div class="bg-card border border-border rounded-[var(--radius-lg)] px-3 py-2.5 flex items-center gap-2 flex-wrap">
        <select v-model="statusFilter" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="loadData">
          <option value="">全部状态</option>
          <option value="active">进行中</option>
          <option value="paused">已暂停</option>
        </select>
        <input
          v-model="assignedFilter"
          type="number"
          placeholder="负责人 UserId（李四=3）"
          class="h-[var(--row-h)] pl-3 pr-3 w-[200px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
          @keyup.enter="loadData"
        />
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" @click="loadData">搜索</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-muted-foreground hover:text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" @click="reset">重置</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-muted-foreground hover:text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" @click="refreshDue">只看本月待办</button>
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
            <tr v-for="view in rows" :key="view.reminder.reminderId" class="border-b border-border last:border-0 hover:bg-subtle transition-colors">
              <td class="px-4 py-2.5 font-mono text-[11px] text-muted-foreground">{{ view.reminder.reminderCode }}</td>
              <td class="px-4 py-2.5 text-foreground">{{ customers.find(c => c.customerId === view.reminder.customerId)?.customerName ?? view.reminder.remark ?? `客户#${view.reminder.customerId}` }}</td>
              <td class="px-4 py-2.5 font-mono text-[11px] text-foreground">{{ view.reminder.skuCode ?? '—' }}</td>
              <td class="px-4 py-2.5 text-foreground">每月 {{ view.dueDay }} 日</td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ view.reminder.action }}</td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ view.reminder.assignedToName ?? view.reminder.assignedTo }}</td>
              <td class="px-4 py-2.5">
                <span :class="[
                  'inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-medium',
                  view.dueState === 'overdue' ? 'bg-destructive-surface text-destructive'
                    : view.dueState === 'due_today' ? 'bg-status-warning-surface text-status-warning'
                    : view.dueState === 'done' ? 'bg-status-success-surface text-status-success'
                    : 'bg-subtle text-muted-foreground',
                ]">
                  <CheckCircle2 v-if="view.dueState === 'done'" :size="11" />
                  {{ dueStateLabel[view.dueState] }}
                </span>
              </td>
              <td class="px-4 py-2.5 text-right whitespace-nowrap">
                <button
                  v-if="perms.hasPerm('crm:customer:manage') && view.dueState !== 'done'"
                  class="h-7 px-2 mr-1 rounded-[var(--radius)] border border-input bg-transparent text-[11px] text-foreground hover:bg-subtle cursor-pointer inline-flex items-center gap-1"
                  @click="handleDone(view)"
                >
                  <CheckCircle2 :size="12" />完成
                </button>
                <button
                  v-if="perms.hasPerm('crm:customer:manage')"
                  class="h-7 px-2 mr-1 rounded-[var(--radius)] border border-input bg-transparent text-[11px] text-foreground hover:bg-subtle cursor-pointer inline-flex items-center gap-1"
                  @click="openEdit(view)"
                >
                  <Pencil :size="12" />编辑
                </button>
                <button
                  v-if="perms.hasPerm('crm:customer:manage')"
                  class="h-7 px-2 rounded-[var(--radius)] border border-input bg-transparent text-[11px] text-destructive hover:bg-destructive-surface cursor-pointer inline-flex items-center gap-1"
                  @click="handleDelete(view)"
                >
                  <Trash2 :size="12" />删除
                </button>
              </td>
            </tr>
            <tr v-if="!loading && rows.length === 0">
              <td colspan="8" class="px-4 py-10 text-center text-[12px] text-muted-foreground">暂无周期性提醒</td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <!-- 新建 / 编辑弹窗 -->
    <div v-if="showDialog" class="fixed inset-0 z-50 flex items-center justify-center bg-black/40" @click.self="showDialog = false">
      <div class="w-[440px] max-w-[92vw] bg-card border border-border rounded-[var(--radius-lg)] p-5 space-y-3 shadow-xl">
        <h3 class="text-[15px] font-semibold text-foreground">{{ editingId ? '编辑提醒' : '新建提醒' }}</h3>
        <label class="block">
          <span class="text-[12px] text-muted-foreground">客户</span>
          <select v-model.number="form.customerId" class="mt-1 w-full h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-background px-3 text-[12px] text-foreground">
            <option :value="null">请选择客户</option>
            <option v-for="c in customers" :key="c.customerId" :value="c.customerId">{{ c.customerName }}</option>
          </select>
        </label>
        <label class="block">
          <span class="text-[12px] text-muted-foreground">SKU 型号（可选，留空表示客户级提醒）</span>
          <input v-model="form.skuCode" placeholder="如 TQ-ETWJ-QC-044-1" class="mt-1 w-full h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-background px-3 text-[12px] text-foreground" />
        </label>
        <div class="flex gap-3">
          <label class="flex-1 block">
            <span class="text-[12px] text-muted-foreground">每月触发日（1-31）</span>
            <input v-model.number="form.dayOfMonth" type="number" min="1" max="31" class="mt-1 w-full h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-background px-3 text-[12px] text-foreground" />
          </label>
          <label class="flex-1 block">
            <span class="text-[12px] text-muted-foreground">状态</span>
            <select v-model="form.status" class="mt-1 w-full h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-background px-3 text-[12px] text-foreground">
              <option value="active">进行中</option>
              <option value="paused">已暂停</option>
            </select>
          </label>
        </div>
        <label class="block">
          <span class="text-[12px] text-muted-foreground">待办动作</span>
          <input v-model="form.action" placeholder="如：主动询问缺货并确认下月订货量" class="mt-1 w-full h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-background px-3 text-[12px] text-foreground" />
        </label>
        <label class="block">
          <span class="text-[12px] text-muted-foreground">备注（可选）</span>
          <input v-model="form.remark" class="mt-1 w-full h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-background px-3 text-[12px] text-foreground" />
        </label>
        <div class="flex justify-end gap-2 pt-2">
          <button class="h-[var(--row-h)] px-4 rounded-[var(--radius)] border border-input bg-transparent text-[12px] text-foreground hover:bg-subtle cursor-pointer" @click="showDialog = false">取消</button>
          <button :disabled="saving" class="h-[var(--row-h)] px-4 rounded-[var(--radius)] border border-input bg-primary text-primary-foreground text-[12px] hover:opacity-90 cursor-pointer disabled:opacity-50" @click="saveForm">{{ saving ? '保存中…' : '保存' }}</button>
        </div>
      </div>
    </div>
  </div>
</template>
