<script setup lang="ts">
import { ref, onMounted, computed } from 'vue'
import { useRouter } from 'vue-router'
import {
  Users, MessageSquare, FileText, ScrollText, BellRing, CheckCircle2, ArrowRight,
} from '@lucide/vue'
import { useUserStore } from '@/store/modules/user'
import { useCrmPermsStore } from '@/store/modules/crmPerms'
import { getSummary } from '@/api/stats'
import type { StatsSummaryResponse } from '@/api/stats/types'
import { getFollowUpDue, markFollowUpDone } from '@/api/followUp'
import type { FollowUpReminderView } from '@/api/followUp/types'
import { getCustomerList } from '@/api/customer'
import PageHeader from '@/components/app/PageHeader.vue'

const router = useRouter()
const userStore = useUserStore()
const perms = useCrmPermsStore()

const summary = ref<StatsSummaryResponse | null>(null)
const loading = ref(false)

const dueRows = ref<FollowUpReminderView[]>([])
const dueLoading = ref(false)
const customerNames = ref<Record<number, string>>({})

async function loadDue(force = false) {
  dueLoading.value = true
  try {
    // /due 由服务端强制数据范围：业务员仅本人、admin 全量，前端无法绕过
    dueRows.value = await getFollowUpDue()
    if (force || Object.keys(customerNames.value).length === 0) {
      try {
        const res = await getCustomerList({ pageNum: 1, pageSize: 500 })
        customerNames.value = Object.fromEntries(res.rows.map(c => [c.customerId, c.customerName]))
      } catch {
        // 客户名映射失败不影响提醒本身展示，用 remark / 客户 ID 兜底
      }
    }
  } catch {
    dueRows.value = []
  } finally {
    dueLoading.value = false
  }
}

async function handleDueDone(view: FollowUpReminderView) {
  try {
    await markFollowUpDone(view.reminder.reminderId)
    await loadDue(true)
  } catch {
    // 失败保持原状，用户可到跟进提醒页重试
  }
}

onMounted(async () => {
  loading.value = true
  const summaryTask = (async () => {
    try {
      summary.value = await getSummary()
    } catch {
      // use placeholder data when backend not available
      summary.value = {
        totalCustomers: 0,
        openInquiries: 0,
        activeContracts: 0,
        totalContractAmount: 0,
        currency: 'CNY',
      }
    } finally {
      loading.value = false
    }
  })()
  await Promise.all([summaryTask, loadDue()])
})

const greeting = computed(() => {
  const h = new Date().getHours()
  if (h < 12) return '早上好'
  if (h < 18) return '下午好'
  return '晚上好'
})

const statCards = [
  {
    label: '客户总数',
    key: 'totalCustomers' as const,
    icon: Users,
    color: 'text-[var(--primary-soft-fg)]',
    bg: 'bg-primary-soft',
    path: '/customer',
  },
  {
    label: '进行中询盘',
    key: 'openInquiries' as const,
    icon: MessageSquare,
    color: 'text-[var(--warning)]',
    bg: 'bg-[color-mix(in_oklch,var(--warning)_12%,transparent)]',
    path: '/inquiry',
  },
  {
    label: '活跃合同',
    key: 'activeContracts' as const,
    icon: ScrollText,
    color: 'text-[var(--success)]',
    bg: 'bg-[color-mix(in_oklch,var(--success)_12%,transparent)]',
    path: '/contract',
  },
  {
    label: '合同总金额',
    key: 'totalContractAmount' as const,
    icon: FileText,
    color: 'text-[var(--info)]',
    bg: 'bg-[color-mix(in_oklch,var(--info)_12%,transparent)]',
    path: '/contract',
    isAmount: true,
  },
]

function formatValue(card: (typeof statCards)[0], val: number): string {
  if (card.isAmount) {
    return new Intl.NumberFormat('zh-CN', {
      minimumFractionDigits: 0,
      maximumFractionDigits: 0,
    }).format(val)
  }
  return String(val)
}

const overdueCount = computed(() => dueRows.value.filter(v => v.dueState === 'overdue').length)
const dueTodayCount = computed(() => dueRows.value.filter(v => v.dueState === 'due_today').length)

const dueStateLabel: Record<string, string> = {
  done: '本月已完成',
  overdue: '已逾期',
  due_today: '今日到期',
  upcoming: '未到期',
  paused: '已暂停',
}

function badgeClass(state: string): string {
  if (state === 'overdue') return 'bg-destructive-surface text-destructive'
  if (state === 'due_today') return 'bg-status-warning-surface text-status-warning'
  if (state === 'done') return 'bg-status-success-surface text-status-success'
  return 'bg-subtle text-muted-foreground'
}

function customerLabel(view: FollowUpReminderView): string {
  return customerNames.value[view.reminder.customerId]
    ?? view.reminder.remark
    ?? `客户#${view.reminder.customerId}`
}
</script>

<template>
  <div>
    <PageHeader
      :title="`${greeting}，${userStore.userName || '用户'}`"
      sub="这是您的 CRM 工作台概览"
    />

    <div class="p-5 space-y-6">
      <!-- Stat cards -->
      <div class="grid grid-cols-4 gap-4">
        <div
          v-for="card in statCards"
          :key="card.key"
          class="bg-card border border-border rounded-[var(--radius-lg)] p-4 cursor-pointer hover:border-primary/40 transition-colors"
          @click="router.push(card.path)"
        >
          <div class="flex items-start justify-between mb-3">
            <span class="text-[12px] text-muted-foreground">{{ card.label }}</span>
            <div :class="[card.bg, 'w-8 h-8 rounded-lg flex items-center justify-center']">
              <component :is="card.icon" :size="16" :class="card.color" />
            </div>
          </div>
          <div v-if="loading" class="h-7 w-16 bg-muted rounded animate-pulse" />
          <div v-else class="text-[22px] font-semibold text-foreground font-mono-tnum">
            {{ summary ? formatValue(card, summary[card.key]) : '—' }}
          </div>
        </div>
      </div>

      <!-- 本月待办提醒 -->
      <div>
        <div class="flex items-center justify-between mb-3">
          <div class="flex items-center gap-2">
            <BellRing :size="16" class="text-[var(--primary)]" />
            <h2 class="text-[14px] font-semibold text-foreground">本月待办提醒</h2>
            <span v-if="!dueLoading" class="text-[11px] text-muted-foreground">
              {{ overdueCount }} 条逾期 · {{ dueTodayCount }} 条今日到期
            </span>
          </div>
          <button
            class="text-[12px] text-primary hover:underline cursor-pointer bg-transparent border-0 inline-flex items-center gap-1"
            @click="router.push('/follow-up')"
          >
            查看全部 <ArrowRight :size="12" />
          </button>
        </div>

        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div v-if="dueLoading" class="px-4 py-6 space-y-2">
            <div v-for="n in 3" :key="n" class="h-8 bg-muted rounded animate-pulse" />
          </div>
          <div v-else-if="dueRows.length === 0" class="px-4 py-8 text-center text-[12px] text-muted-foreground">
            本月暂无待办提醒
          </div>
          <div
            v-for="view in dueRows"
            v-else
            :key="view.reminder.reminderId"
            class="flex items-center gap-3 px-4 py-2.5 border-b border-border last:border-0 hover:bg-subtle transition-colors"
          >
            <span
              :class="[
                'inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-medium shrink-0',
                badgeClass(view.dueState),
              ]"
            >
              <CheckCircle2 v-if="view.dueState === 'done'" :size="11" />
              {{ dueStateLabel[view.dueState] ?? view.dueState }}
            </span>
            <div class="min-w-0 flex-1">
              <div class="text-[12px] text-foreground truncate">
                {{ customerLabel(view) }}
                <span v-if="view.reminder.skuCode" class="font-mono text-[11px] text-muted-foreground">
                  · {{ view.reminder.skuCode }}
                </span>
              </div>
              <div class="text-[11px] text-muted-foreground truncate">
                每月 {{ view.dueDay }} 日 · {{ view.reminder.action }}
              </div>
            </div>
            <button
              v-if="perms.hasPerm('crm:customer:manage') && view.dueState !== 'done'"
              class="h-7 px-2 shrink-0 rounded-[var(--radius)] border border-input bg-transparent text-[11px] text-foreground hover:bg-subtle cursor-pointer inline-flex items-center gap-1"
              @click="handleDueDone(view)"
            >
              <CheckCircle2 :size="12" />完成
            </button>
          </div>
        </div>
      </div>

      <!-- Quick links -->
      <div>
        <h2 class="text-[14px] font-semibold text-foreground mb-3">快捷入口</h2>
        <div class="flex flex-wrap gap-3">
          <button
            class="flex items-center gap-2 px-4 py-2 bg-card border border-border rounded-[var(--radius)] text-[13px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer"
            @click="router.push('/customer')"
          >
            <Users :size="14" class="text-muted-foreground" />
            新建客户
          </button>
          <button
            class="flex items-center gap-2 px-4 py-2 bg-card border border-border rounded-[var(--radius)] text-[13px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer"
            @click="router.push('/inquiry')"
          >
            <MessageSquare :size="14" class="text-muted-foreground" />
            录入询盘
          </button>
          <button
            class="flex items-center gap-2 px-4 py-2 bg-card border border-border rounded-[var(--radius)] text-[13px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer"
            @click="router.push('/quote')"
          >
            <FileText :size="14" class="text-muted-foreground" />
            查看报价
          </button>
          <button
            class="flex items-center gap-2 px-4 py-2 bg-card border border-border rounded-[var(--radius)] text-[13px] text-foreground hover:border-primary/40 hover:bg-[var(--subtle)] transition-colors cursor-pointer"
            @click="router.push('/contract')"
          >
            <ScrollText :size="14" class="text-muted-foreground" />
            合同管理
          </button>
        </div>
      </div>
    </div>
  </div>
</template>
