<script setup lang="ts">
import { ref, computed, onActivated } from 'vue'
import { Plus, Search, X } from '@lucide/vue'
import { getLeadList, createLead, updateLeadStage, convertLead } from '@/api/lead'
import type { LeadRow, LeadQuery, CreateLeadRequest } from '@/api/lead/types'
import { sourceLabel, modelLabel, stageLabel } from '@/api/lead/types'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useCustomFilter } from '@/composables/useCustomFilter'
import { LEAD_FIELDS } from '@/lib/crmFilterFields'
import type { FilterGroup } from '@/lib/filterRules'
import { useCrmPermsStore } from '@/store/modules/crmPerms'

const perms = useCrmPermsStore()
const rows = ref<LeadRow[]>([])
const total = ref(0)
const loading = ref(false)
const pageNum = ref(1)
const pageSize = 20

const keyword = ref('')
const sourceFilter = ref('')
const stageFilter = ref('')

async function loadData() {
  loading.value = true
  try {
    const params: LeadQuery & { pageNum: number; pageSize: number } = {
      keyword: keyword.value || undefined,
      source: sourceFilter.value || undefined,
      stage: stageFilter.value || undefined,
      pageNum: pageNum.value,
      pageSize,
      rules: cf.rulesParam.value,
    }
    const res = await getLeadList(params)
    rows.value = res.rows
    total.value = res.total
  } finally {
    loading.value = false
  }
}

const cf = useCustomFilter({
  pageKey: 'crm-lead',
  tabPath: '/lead',
  onChanged: () => { pageNum.value = 1; void loadData() },
})

async function countMatches(group: FilterGroup): Promise<number> {
  const res = await getLeadList({
    keyword: keyword.value || undefined,
    source: sourceFilter.value || undefined,
    stage: stageFilter.value || undefined,
    pageNum: 1,
    pageSize: 1,
    rules: group.rules.length ? JSON.stringify(group) : undefined,
  })
  return res.total
}

function search() { pageNum.value = 1; loadData() }
function reset() {
  keyword.value = ''; sourceFilter.value = ''; stageFilter.value = ''
  cf.reset()
}
const totalPages = computed(() => Math.max(1, Math.ceil(total.value / pageSize)))
function prevPage() { if (pageNum.value > 1) { pageNum.value--; loadData() } }
function nextPage() { if (pageNum.value < totalPages.value) { pageNum.value++; loadData() } }

// 新建线索
const dialogOpen = ref(false)
const form = ref<CreateLeadRequest>({
  leadName: '', sourceChannel: 'baidu', businessModel: 'franchise',
  stage: 'new', intentLevel: 'B', contactName: '', phone: '', remark: '',
})
function openCreateDialog() {
  form.value = { leadName: '', sourceChannel: 'baidu', businessModel: 'franchise', stage: 'new', intentLevel: 'B', contactName: '', phone: '', remark: '' }
  dialogOpen.value = true
}
async function handleSubmit() {
  if (!form.value.leadName.trim()) return
  try { await createLead(form.value); dialogOpen.value = false; search() }
  catch (e) { console.error(e) }
}

// 推进阶段：新线索 → 已联系 → 已确认意向
const stageFlow: Record<string, string> = { new: 'contacted', contacted: 'qualified' }
async function advanceStage(row: LeadRow) {
  const next = stageFlow[row.stage]
  if (!next) return
  try { await updateLeadStage(row.leadId, { stage: next }); loadData() }
  catch (e) { console.error(e) }
}

async function handleConvert(row: LeadRow) {
  if (row.convertedCustomerId) { alert('该线索已转化，无需重复操作'); return }
  if (!confirm(`确认将「${row.leadName}」转化为正式客户？`)) return
  try {
    await convertLead(row.leadId, { level: row.intentLevel ?? 'C' })
    loadData()
  } catch (e) { console.error(e) }
}

function stageClass(stage: string): string {
  if (stage === 'converted') return 'bg-[color-mix(in_oklch,var(--success)_14%,transparent)] text-[var(--success)]'
  if (stage === 'qualified') return 'bg-primary-soft text-[var(--primary-soft-fg)]'
  if (stage === 'lost') return 'bg-muted text-muted-foreground'
  return 'bg-[color-mix(in_oklch,var(--warning)_14%,transparent)] text-[var(--warning)]'
}

onActivated(() => { cf.refreshViews(); void loadData() })
</script>

<template>
  <div>
    <PageHeader title="线索管理" :sub="`共 ${total} 条潜客线索`">
      <template #actions>
        <button
          v-if="perms.hasPerm('crm:lead:manage')"
          class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium hover:brightness-105 transition-all cursor-pointer border-0"
          @click="openCreateDialog"
        >
          <Plus :size="13" />新建线索
        </button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="cf" :fields="LEAD_FIELDS" :count-matches="countMatches" />

      <div class="bg-card border border-border rounded-[var(--radius-lg)] px-3 py-2.5 flex items-center gap-2 flex-wrap">
        <div class="relative">
          <Search :size="13" class="absolute left-2.5 top-1/2 -translate-y-1/2 text-muted-foreground pointer-events-none" />
          <input
            v-model="keyword"
            placeholder="搜索线索名称/联系人..."
            class="h-[var(--row-h)] pl-7 pr-3 w-[220px] rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring"
            @keyup.enter="search"
          />
        </div>
        <select v-model="sourceFilter" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="search">
          <option value="">全部来源</option>
          <option value="wechat_private">企微私域</option>
          <option value="1688">1688</option>
          <option value="baidu">百度百家号</option>
          <option value="douyin">抖音</option>
        </select>
        <select v-model="stageFilter" class="h-[var(--row-h)] rounded-[var(--radius)] border border-input bg-card px-3 text-[12px] text-foreground focus-visible:outline-none" @change="search">
          <option value="">全部阶段</option>
          <option v-for="(label, key) in stageLabel" :key="key" :value="key">{{ label }}</option>
        </select>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent" @click="search">搜索</button>
        <button class="h-[var(--row-h)] px-3 rounded-[var(--radius)] border border-input text-[12px] text-muted-foreground hover:text-foreground hover:bg-subtle transition-colors cursor-pointer bg-transparent flex items-center gap-1" @click="reset">
          <X :size="11" />重置
        </button>
      </div>

      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <table class="w-full text-[12px]">
          <thead>
            <tr class="border-b border-border text-muted-foreground text-left">
              <th class="px-4 py-2.5 font-medium">线索编号</th>
              <th class="px-4 py-2.5 font-medium">线索名称</th>
              <th class="px-4 py-2.5 font-medium">来源渠道</th>
              <th class="px-4 py-2.5 font-medium">业务模式</th>
              <th class="px-4 py-2.5 font-medium">阶段</th>
              <th class="px-4 py-2.5 font-medium">意向</th>
              <th class="px-4 py-2.5 font-medium">联系人</th>
              <th class="px-4 py-2.5 font-medium text-right">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="row in rows" :key="row.leadId" class="border-b border-border last:border-0 hover:bg-subtle transition-colors">
              <td class="px-4 py-2.5 font-mono text-[11px] text-muted-foreground">{{ row.leadCode }}</td>
              <td class="px-4 py-2.5 font-medium text-foreground">{{ row.leadName }}</td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ row.sourceChannel ? sourceLabel[row.sourceChannel] ?? row.sourceChannel : '—' }}</td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ row.businessModel ? modelLabel[row.businessModel] ?? row.businessModel : '—' }}</td>
              <td class="px-4 py-2.5">
                <span class="inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-medium" :class="stageClass(row.stage)">{{ stageLabel[row.stage] ?? row.stage }}</span>
              </td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ row.intentLevel ?? '—' }}</td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ row.contactName ?? '—' }}</td>
              <td class="px-4 py-2.5 text-right whitespace-nowrap">
                <button
                  v-if="perms.hasPerm('crm:lead:manage') && (row.stage === 'new' || row.stage === 'contacted')"
                  class="h-7 px-2 mr-1 rounded-[var(--radius)] border border-input bg-transparent text-[11px] text-foreground hover:bg-subtle cursor-pointer"
                  @click="advanceStage(row)"
                >推进</button>
                <button
                  v-if="perms.hasPerm('crm:lead:manage') && row.stage !== 'converted' && row.stage !== 'lost' && row.convertedCustomerId == null"
                  class="h-7 px-2 rounded-[var(--radius)] bg-primary text-primary-foreground text-[11px] font-medium border-0 hover:brightness-105 cursor-pointer"
                  @click="handleConvert(row)"
                >转为客户</button>
                <span v-else-if="row.convertedCustomerId" class="text-[11px] text-muted-foreground">已转化 #{{ row.convertedCustomerId }}</span>
              </td>
            </tr>
            <tr v-if="!rows.length && !loading">
              <td colspan="8" class="px-4 py-10 text-center text-muted-foreground">暂无线索数据</td>
            </tr>
          </tbody>
        </table>
      </div>

      <div class="flex items-center justify-between text-[12px] text-muted-foreground">
        <span>共 {{ total }} 条 · 第 {{ pageNum }} / {{ totalPages }} 页</span>
        <div class="flex gap-2">
          <button class="h-8 px-3 rounded-[var(--radius)] border border-input bg-transparent text-[12px] text-foreground hover:bg-subtle cursor-pointer disabled:opacity-40" :disabled="pageNum <= 1" @click="prevPage">上一页</button>
          <button class="h-8 px-3 rounded-[var(--radius)] border border-input bg-transparent text-[12px] text-foreground hover:bg-subtle cursor-pointer disabled:opacity-40" :disabled="pageNum >= totalPages" @click="nextPage">下一页</button>
        </div>
      </div>
    </div>

    <div v-if="dialogOpen" class="fixed inset-0 z-50 bg-black/40 flex items-center justify-center p-4" @click.self="dialogOpen = false">
      <div class="bg-card border border-border rounded-[var(--radius-lg)] w-full max-w-[440px] p-5 space-y-3">
        <h3 class="text-[14px] font-medium text-foreground">新建线索</h3>
        <div class="space-y-2">
          <label class="block text-[12px] text-muted-foreground">线索名称</label>
          <input v-model="form.leadName" placeholder="如：百度·潮玩加盟意向-北京" class="w-full h-9 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring" />
          <div class="grid grid-cols-2 gap-2">
            <div>
              <label class="block text-[12px] text-muted-foreground mb-1">来源渠道</label>
              <select v-model="form.sourceChannel" class="w-full h-9 px-2 rounded-[var(--radius)] border border-input bg-card text-[12px] text-foreground">
                <option v-for="(label, key) in sourceLabel" :key="key" :value="key">{{ label }}</option>
              </select>
            </div>
            <div>
              <label class="block text-[12px] text-muted-foreground mb-1">业务模式</label>
              <select v-model="form.businessModel" class="w-full h-9 px-2 rounded-[var(--radius)] border border-input bg-card text-[12px] text-foreground">
                <option v-for="(label, key) in modelLabel" :key="key" :value="key">{{ label }}</option>
              </select>
            </div>
          </div>
          <div class="grid grid-cols-2 gap-2">
            <div>
              <label class="block text-[12px] text-muted-foreground mb-1">联系人</label>
              <input v-model="form.contactName" class="w-full h-9 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground focus-visible:outline-none" />
            </div>
            <div>
              <label class="block text-[12px] text-muted-foreground mb-1">电话</label>
              <input v-model="form.phone" class="w-full h-9 px-3 rounded-[var(--radius)] border border-input bg-background text-[12px] text-foreground focus-visible:outline-none" />
            </div>
          </div>
        </div>
        <div class="flex justify-end gap-2 pt-2">
          <button class="h-9 px-4 rounded-[var(--radius)] border border-input bg-transparent text-[12px] text-foreground hover:bg-subtle cursor-pointer" @click="dialogOpen = false">取消</button>
          <button class="h-9 px-4 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] font-medium border-0 hover:brightness-105 cursor-pointer" @click="handleSubmit">创建</button>
        </div>
      </div>
    </div>
  </div>
</template>
