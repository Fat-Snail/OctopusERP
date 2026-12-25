<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import { Plus, Trash2, CheckCircle, XCircle } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'
import { BLACKLIST_FIELDS, RISK_RULE_FIELDS, RISK_REVIEW_FIELDS } from '@/lib/omsFilterFields'
import Modal from '@/components/ui/Modal.vue'
import { useOmsPermsStore } from '@/store/modules/omsPerms'
import { maskText } from '@/utils/sensitive'

// 黑名单 / 风控规则 / 复核放行全部是 oms:risk:manage（策略层，当前仅 admin）。
const perms = useOmsPermsStore()
import {
  getBlacklist, addBlacklist, deleteBlacklist, getRiskRules, createRiskRule, deleteRiskRule,
  getRiskReviews, approveRiskReview, rejectRiskReview,
  type RiskBlacklist, type RiskRule, type RiskReview,
} from '@/api'

const tab = ref<'blacklist' | 'rules' | 'reviews'>('blacklist')
const blacklist = ref<RiskBlacklist[]>([])
const rules = ref<RiskRule[]>([])
const reviews = ref<RiskReview[]>([])

const { filteredRows: filteredBlacklist, ...blacklistFilter } = useLocalCustomFilter({ rows: blacklist, fields: BLACKLIST_FIELDS, pageKey: 'oms-risk-blacklist', tabPath: '/risk' })
const { filteredRows: filteredRiskRules, ...riskRuleFilter } = useLocalCustomFilter({ rows: rules, fields: RISK_RULE_FIELDS, pageKey: 'oms-risk-rules', tabPath: '/risk' })
const { filteredRows: filteredReviews, ...reviewFilter } = useLocalCustomFilter({ rows: reviews, fields: RISK_REVIEW_FIELDS, pageKey: 'oms-risk-reviews', tabPath: '/risk' })
const open = ref(false)
const error = ref('')
const notice = ref('')

const blForm = reactive({ matchType: 'buyer', matchValue: '', reason: '' })
const ruleForm = reactive({
  ruleName: '', ruleType: 'large_amount', shopId: null as number | null, priority: 100,
  isActive: true, action: 'review', conditionsJson: '{"maxAmount":5000}',
})

const matchLabels: Record<string, string> = { buyer: '买家', phone: '电话', address: '地址' }
const ruleLabels: Record<string, string> = {
  high_frequency: '高频下单', large_amount: '大额订单', cross_region: '异地订单',
}

async function loadBlacklist() {
  try { blacklist.value = await getBlacklist() } catch { blacklist.value = [] }
}
async function loadRules() {
  try { rules.value = await getRiskRules() } catch { rules.value = [] }
}
async function loadReviews() {
  try { reviews.value = await getRiskReviews() } catch { reviews.value = [] }
}

async function submitBlacklist() {
  error.value = ''
  if (!blForm.matchValue.trim()) { error.value = '请填写匹配值'; return }
  try {
    await addBlacklist({ ...blForm })
    open.value = false
    blForm.matchValue = ''
    await loadBlacklist()
  } catch (e) { error.value = (e as Error).message }
}

async function submitRule() {
  error.value = ''
  try { JSON.parse(ruleForm.conditionsJson) } catch { error.value = '条件必须是合法 JSON'; return }
  try {
    await createRiskRule({ ...ruleForm })
    open.value = false
    await loadRules()
  } catch (e) { error.value = (e as Error).message }
}

async function removeBlacklist(id: number) {
  if (!window.confirm('确认删除该黑名单项？')) return
  await deleteBlacklist(id)
  await loadBlacklist()
}
async function removeRule(id: number) {
  if (!window.confirm('确认删除该风控规则？')) return
  await deleteRiskRule(id)
  await loadRules()
}
async function review(r: RiskReview, approve: boolean) {
  const note = window.prompt(approve ? '复核通过备注' : '复核驳回原因', '') ?? ''
  notice.value = ''
  try {
    if (approve) await approveRiskReview(r.reviewId, note)
    else await rejectRiskReview(r.reviewId, note)
    notice.value = approve ? '已放行订单' : '已驳回并取消订单'
  } catch (e) { error.value = (e as Error).message }
  await loadReviews()
}

function openCreate() { error.value = ''; open.value = true }

onMounted(async () => { await loadBlacklist(); await loadRules(); await loadReviews() })
</script>

<template>
  <div>
    <PageHeader title="风控与复核" sub="黑名单拦截、异常订单检测与人工复核队列">
      <template #actions>
        <button v-if="perms.hasPerm('oms:risk:manage')" class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium border-0 cursor-pointer" @click="openCreate"><Plus :size="14" /> {{ tab === 'rules' ? '新增规则' : '新增黑名单' }}</button>
      </template>
    </PageHeader>
    <div class="p-5 space-y-4">
      <div class="flex gap-1 border-b border-border">
        <button class="px-4 py-2 text-[12px] border-0 bg-transparent cursor-pointer" :class="tab === 'blacklist' ? 'text-primary border-b-2 border-primary' : 'text-muted-foreground'" @click="tab='blacklist'">黑名单</button>
        <button class="px-4 py-2 text-[12px] border-0 bg-transparent cursor-pointer" :class="tab === 'rules' ? 'text-primary border-b-2 border-primary' : 'text-muted-foreground'" @click="tab='rules'">风控规则</button>
        <button class="px-4 py-2 text-[12px] border-0 bg-transparent cursor-pointer" :class="tab === 'reviews' ? 'text-primary border-b-2 border-primary' : 'text-muted-foreground'" @click="tab='reviews'; loadReviews()">复核队列</button>
      </div>
      <p v-if="error" class="text-[12px] text-danger">{{ error }}</p>
      <p v-if="notice" class="text-[12px] text-primary">{{ notice }}</p>

      <CustomFilterBar v-if="tab === 'blacklist'" :filter="blacklistFilter" :fields="BLACKLIST_FIELDS" :count-matches="blacklistFilter.countMatches" />
      <!-- 黑名单 -->
      <div v-if="tab === 'blacklist'" class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <table class="w-full text-[12px]">
          <thead class="bg-muted text-muted-foreground"><tr>
            <th class="text-left px-4 py-2.5 font-medium">类型</th><th class="text-left px-4 py-2.5 font-medium">匹配值</th>
            <th class="text-left px-4 py-2.5 font-medium">原因</th><th class="text-left px-4 py-2.5 font-medium">到期</th>
            <th class="text-right px-4 py-2.5 font-medium">操作</th>
          </tr></thead>
          <tbody>
            <tr v-if="filteredBlacklist.length === 0"><td colspan="5" class="text-center py-8 text-muted-foreground">暂无黑名单项</td></tr>
            <tr v-for="b in filteredBlacklist" :key="b.blacklistId" class="border-t border-border">
              <td class="px-4 py-2.5">{{ matchLabels[b.matchType] || b.matchType }}</td>
              <td class="px-4 py-2.5 font-mono">{{ maskText(b.matchValue, perms.canViewSensitive) }}</td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ b.reason || '—' }}</td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ b.expiresAt?.slice(0, 16) || '永久' }}</td>
              <td class="px-4 py-2.5 text-right">
                <button v-if="perms.hasPerm('oms:risk:manage')" class="p-1 border-0 bg-transparent text-muted-foreground hover:text-danger cursor-pointer" title="删除" @click="removeBlacklist(b.blacklistId)"><Trash2 :size="14" /></button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- 风控规则 -->
      <div v-else-if="tab === 'rules'" class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden p-3 space-y-3">
      <CustomFilterBar :filter="riskRuleFilter" :fields="RISK_RULE_FIELDS" :count-matches="riskRuleFilter.countMatches" />
        <table class="w-full text-[12px]">
          <thead class="bg-muted text-muted-foreground"><tr>
            <th class="text-left px-4 py-2.5 font-medium">规则名称</th><th class="text-left px-4 py-2.5 font-medium">类型</th>
            <th class="text-left px-4 py-2.5 font-medium">动作</th><th class="text-left px-4 py-2.5 font-medium">优先级</th>
            <th class="text-left px-4 py-2.5 font-medium">条件</th><th class="text-right px-4 py-2.5 font-medium">操作</th>
          </tr></thead>
          <tbody>
            <tr v-if="filteredRiskRules.length === 0"><td colspan="6" class="text-center py-8 text-muted-foreground">暂无风控规则</td></tr>
            <tr v-for="r in filteredRiskRules" :key="r.ruleId" class="border-t border-border">
              <td class="px-4 py-2.5 font-medium">{{ r.ruleName }}</td>
              <td class="px-4 py-2.5">{{ ruleLabels[r.ruleType] || r.ruleType }}</td>
              <td class="px-4 py-2.5"><span class="px-2 py-0.5 rounded text-[11px]" :class="r.action === 'block' ? 'bg-muted text-danger' : 'bg-muted text-primary'">{{ r.action === 'block' ? '直接拦截' : '人工复核' }}</span></td>
              <td class="px-4 py-2.5 font-mono-tnum">{{ r.priority }}</td>
              <td class="px-4 py-2.5 text-muted-foreground max-w-[220px] truncate font-mono">{{ maskText(r.conditionsJson, perms.canViewSensitive) }}</td>
              <td class="px-4 py-2.5 text-right">
                <button v-if="perms.hasPerm('oms:risk:manage')" class="p-1 border-0 bg-transparent text-muted-foreground hover:text-danger cursor-pointer" title="删除" @click="removeRule(r.ruleId)"><Trash2 :size="14" /></button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- 复核队列 -->
      <CustomFilterBar v-if="tab === 'reviews'" :filter="reviewFilter" :fields="RISK_REVIEW_FIELDS" :count-matches="reviewFilter.countMatches" />
      <div v-else class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <table class="w-full text-[12px]">
          <thead class="bg-muted text-muted-foreground"><tr>
            <th class="text-left px-4 py-2.5 font-medium">复核单</th><th class="text-left px-4 py-2.5 font-medium">订单</th>
            <th class="text-left px-4 py-2.5 font-medium">来源</th><th class="text-left px-4 py-2.5 font-medium">原因</th>
            <th class="text-left px-4 py-2.5 font-medium">状态</th><th class="text-right px-4 py-2.5 font-medium">操作</th>
          </tr></thead>
          <tbody>
            <tr v-if="filteredReviews.length === 0"><td colspan="6" class="text-center py-8 text-muted-foreground">暂无复核任务</td></tr>
            <tr v-for="v in filteredReviews" :key="v.reviewId" class="border-t border-border">
              <td class="px-4 py-2.5 font-mono-tnum">#{{ v.reviewId }}</td>
              <td class="px-4 py-2.5 font-mono-tnum">{{ v.orderId }}</td>
              <td class="px-4 py-2.5 font-mono">{{ v.source }}</td>
              <td class="px-4 py-2.5 text-muted-foreground max-w-[200px] truncate">{{ maskText(v.reason, perms.canViewSensitive) }}</td>
              <td class="px-4 py-2.5">{{ v.status }}</td>
              <td class="px-4 py-2.5 text-right whitespace-nowrap">
                <template v-if="v.status === 'pending'">
                  <button v-if="perms.hasPerm('oms:risk:manage')" class="inline-flex items-center gap-1 px-2 py-1 text-[11px] bg-primary text-primary-foreground rounded border-0 cursor-pointer" @click="review(v, true)"><CheckCircle :size="12" /> 放行</button>
                  <button v-if="perms.hasPerm('oms:risk:manage')" class="inline-flex items-center gap-1 px-2 py-1 text-[11px] border border-border rounded bg-card cursor-pointer" @click="review(v, false)"><XCircle :size="12" /> 驳回</button>
                </template>
                <span v-else class="text-muted-foreground">{{ v.operator || '—' }}</span>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <Modal :open="open" :title="tab === 'rules' ? '新增风控规则' : '新增黑名单'" @close="open = false">
      <div v-if="tab === 'blacklist'" class="space-y-3">
        <label class="block text-[12px]">匹配类型
          <select v-model="blForm.matchType" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card">
            <option value="buyer">买家</option><option value="phone">电话</option><option value="address">地址关键词</option>
          </select>
        </label>
        <label class="block text-[12px]">匹配值<input v-model="blForm.matchValue" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
        <label class="block text-[12px]">原因<input v-model="blForm.reason" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
      </div>
      <div v-else class="space-y-3">
        <label class="block text-[12px]">规则名称<input v-model="ruleForm.ruleName" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
        <div class="grid grid-cols-2 gap-3">
          <label class="block text-[12px]">规则类型
            <select v-model="ruleForm.ruleType" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card">
              <option value="large_amount">大额订单</option><option value="high_frequency">高频下单</option><option value="cross_region">异地订单</option>
            </select>
          </label>
          <label class="block text-[12px]">命中动作
            <select v-model="ruleForm.action" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card">
              <option value="review">人工复核</option><option value="block">直接拦截</option>
            </select>
          </label>
        </div>
        <div class="grid grid-cols-2 gap-3">
          <label class="block text-[12px]">优先级<input v-model.number="ruleForm.priority" type="number" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
          <label class="flex items-center gap-2 text-[12px] mt-5"><input v-model="ruleForm.isActive" type="checkbox" class="accent-current" /> 启用</label>
        </div>
        <label class="block text-[12px]">条件 JSON<textarea v-model="ruleForm.conditionsJson" rows="3" class="mt-1 w-full px-2 py-1.5 border border-border rounded bg-card font-mono text-[11px]"></textarea></label>
        <p class="text-[11px] text-muted-foreground">大额：maxAmount；高频：windowMinutes/maxOrders；异地：allowedRegions</p>
      </div>
      <p v-if="error" class="text-[12px] text-danger">{{ error }}</p>
      <template #footer>
        <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="open = false">取消</button>
        <button class="px-3 py-1.5 bg-primary text-primary-foreground rounded text-[12px] cursor-pointer border-0" @click="tab === 'rules' ? submitRule() : submitBlacklist()">保存</button>
      </template>
    </Modal>
  </div>
</template>
