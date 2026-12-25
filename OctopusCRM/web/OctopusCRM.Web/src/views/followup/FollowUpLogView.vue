<script setup lang="ts">
import { onActivated, ref } from 'vue'
import { useRouter } from 'vue-router'
import { RefreshCw } from '@lucide/vue'
import { getFollowUpLog } from '@/api/customer'
import type { FollowUpLogRow } from '@/api/customer/types'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useCustomFilter } from '@/composables/useCustomFilter'
import { FOLLOW_UP_LOG_FIELDS } from '@/lib/crmFilterFields'
import type { FilterGroup } from '@/lib/filterRules'

const router = useRouter()
const rows = ref<FollowUpLogRow[]>([])
const loading = ref(false)
const errorMsg = ref('')

const ownerFilter = ref('')
const customerFilter = ref('')
const keywordFilter = ref('')
const fromFilter = ref('')
const toFilter = ref('')

async function loadData() {
  loading.value = true
  errorMsg.value = ''
  try {
    const params: { ownerUserId?: number; customer?: string; keyword?: string; from?: string; to?: string; rules?: string } = {}
    if (ownerFilter.value) params.ownerUserId = Number(ownerFilter.value)
    if (customerFilter.value.trim()) params.customer = customerFilter.value.trim()
    if (keywordFilter.value.trim()) params.keyword = keywordFilter.value.trim()
    if (fromFilter.value) params.from = fromFilter.value
    if (toFilter.value) params.to = toFilter.value
    params.rules = cf.rulesParam.value
    rows.value = await getFollowUpLog(params)
  } catch (e) {
    rows.value = []
    errorMsg.value = e instanceof Error ? e.message : '加载跟进日志失败'
  } finally {
    loading.value = false
  }
}

const cf = useCustomFilter({
  pageKey: 'crm-followup-log',
  tabPath: '/follow-up-log',
  onChanged: () => { void loadData() },
})

async function countMatches(group: FilterGroup): Promise<number> {
  const params: { ownerUserId?: number; customer?: string; keyword?: string; from?: string; to?: string; rules?: string } = {
    rules: group.rules.length ? JSON.stringify(group) : undefined,
  }
  if (ownerFilter.value) params.ownerUserId = Number(ownerFilter.value)
  if (customerFilter.value.trim()) params.customer = customerFilter.value.trim()
  if (keywordFilter.value.trim()) params.keyword = keywordFilter.value.trim()
  if (fromFilter.value) params.from = fromFilter.value
  if (toFilter.value) params.to = toFilter.value
  return (await getFollowUpLog(params)).length
}

function reset() {
  ownerFilter.value = ''
  customerFilter.value = ''
  keywordFilter.value = ''
  fromFilter.value = ''
  toFilter.value = ''
  cf.reset()
}

function formatTime(value: string): string {
  const d = new Date(value)
  return Number.isNaN(d.getTime()) ? value : d.toLocaleString('zh-CN', { hour12: false })
}

function sourceLabel(source: string): string {
  return source === 'reminder' ? '提醒完成' : '手动登记'
}

onActivated(() => { cf.refreshViews(); void loadData() })
</script>

<template>
  <div>
    <PageHeader title="跟进日志" sub="集团账号查看销售跟进留痕，含客户详情登记与周期性提醒完成">
      <template #actions>
        <span class="text-[11px] text-muted-foreground">最多展示最近 500 条</span>
      </template>
    </PageHeader>

    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="cf" :fields="FOLLOW_UP_LOG_FIELDS" :count-matches="countMatches" />

      <div class="bg-card border border-border rounded-[var(--radius-lg)] px-3 py-2.5 flex flex-wrap items-center gap-2">
        <input
          v-model="ownerFilter"
          type="number"
          placeholder="负责人 UserId（李四=3）"
          class="h-[var(--row-h)] px-3 w-[170px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
          @keyup.enter="loadData"
        />
        <input
          v-model="customerFilter"
          placeholder="客户名称/编码"
          class="h-[var(--row-h)] px-3 w-[170px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
          @keyup.enter="loadData"
        />
        <input
          v-model="keywordFilter"
          placeholder="跟进内容/下一步/记录人"
          class="h-[var(--row-h)] px-3 w-[220px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
          @keyup.enter="loadData"
        />
        <input v-model="fromFilter" type="date" class="h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
        <span class="text-[12px] text-muted-foreground">至</span>
        <input v-model="toFilter" type="date" class="h-[var(--row-h)] px-2 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground" />
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input bg-primary text-primary-foreground text-[12px] cursor-pointer inline-flex items-center gap-1" @click="loadData">
          <RefreshCw :size="12" />刷新
        </button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input bg-transparent text-[12px] text-muted-foreground hover:text-foreground cursor-pointer" @click="reset">重置</button>
      </div>

      <div v-if="errorMsg" class="bg-destructive-surface border border-destructive/30 rounded-[var(--radius-lg)] px-4 py-3 text-[12px] text-destructive">
        {{ errorMsg }}
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <table class="w-full text-[12px]">
          <thead>
            <tr class="border-b border-border text-muted-foreground text-left">
              <th class="px-4 py-2.5 font-medium">联系时间</th>
              <th class="px-4 py-2.5 font-medium">客户</th>
              <th class="px-4 py-2.5 font-medium">负责人</th>
              <th class="px-4 py-2.5 font-medium">记录人</th>
              <th class="px-4 py-2.5 font-medium">来源</th>
              <th class="px-4 py-2.5 font-medium">跟进内容</th>
              <th class="px-4 py-2.5 font-medium">下一步</th>
              <th class="px-4 py-2.5 font-medium text-right">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="row in rows" :key="row.followUpId" class="border-b border-border last:border-0 hover:bg-subtle transition-colors">
              <td class="px-4 py-2.5 whitespace-nowrap text-muted-foreground">{{ formatTime(row.contactedAt) }}</td>
              <td class="px-4 py-2.5 text-foreground">{{ row.customerName }}<div class="text-[10px] text-muted-foreground font-mono">{{ row.customerCode }}</div></td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ row.ownerName ?? row.ownerUserId ?? '—' }}</td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ row.createdByName ?? row.createdBy }}</td>
              <td class="px-4 py-2.5">
                <span class="inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium bg-subtle text-muted-foreground">
                  {{ sourceLabel(row.source) }}
                </span>
              </td>
              <td class="px-4 py-2.5 text-foreground max-w-[380px]">{{ row.content }}</td>
              <td class="px-4 py-2.5 text-muted-foreground max-w-[220px]">{{ row.nextAction ?? '—' }}</td>
              <td class="px-4 py-2.5 text-right whitespace-nowrap">
                <button class="h-7 px-2 rounded-[var(--radius)] border border-input bg-transparent text-[11px] text-foreground hover:bg-subtle cursor-pointer" @click="router.push(`/customer?keyword=${encodeURIComponent(row.customerCode)}`)">查看客户</button>
              </td>
            </tr>
            <tr v-if="!loading && !errorMsg && rows.length === 0">
              <td colspan="8" class="px-4 py-8 text-center text-[12px] text-muted-foreground">暂无跟进日志</td>
            </tr>
            <tr v-if="loading">
              <td colspan="8" class="px-4 py-6 text-center text-[12px] text-muted-foreground">加载中...</td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>
  </div>
</template>
