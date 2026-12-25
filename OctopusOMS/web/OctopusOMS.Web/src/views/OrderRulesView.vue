<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { Plus, Pencil, Trash2 } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'
import { ORDER_RULE_FIELDS } from '@/lib/omsFilterFields'
import Modal from '@/components/ui/Modal.vue'
import { useOmsPermsStore } from '@/store/modules/omsPerms'

// 订单规则/风控/渠道配置属于「改变所有人如何被对待」的策略层，
// 统一由 oms:rule:manage 等控制，当前仅 admin。
const perms = useOmsPermsStore()
import {
  getOrderRules, createOrderRule, updateOrderRule, deleteOrderRule, getShops,
  type OrderRule, type OrderRuleInput, type Shop,
} from '@/api'

const rows = ref<OrderRule[]>([])

const { filteredRows, ...filter } = useLocalCustomFilter({ rows, fields: ORDER_RULE_FIELDS, pageKey: 'oms-order-rules', tabPath: '/order-rules' })
const shops = ref<Shop[]>([])
const loading = ref(false)
const open = ref(false)
const editingId = ref<number | null>(null)
const error = ref('')

const blank = (): OrderRuleInput => ({
  ruleName: '', ruleType: 'merge', shopId: null, channelId: null,
  priority: 100, isActive: true, conditionsJson: '{}', actionsJson: '{}',
})
const form = reactive<OrderRuleInput>(blank())

const typeLabel: Record<string, string> = {
  merge: '合单', split: '拆单', presale: '预售', gift: '赠品',
}

const hints = computed(() => {
  switch (form.ruleType) {
    case 'merge': return '条件：sameCustomerAddress: true, timeWindowMinutes: 30；动作留 {}'
    case 'split': return '条件：maxItemsPerOrder: 2 或 maxAmountPerOrder: 5000；动作留 {}'
    case 'presale': return '条件：skuCodes: ["SKU1"]；动作留 {}'
    case 'gift': return '条件：minAmount: 500；动作：giftSkuCode / giftProductName / giftQuantity'
    default: return ''
  }
})

async function load() {
  loading.value = true
  try { rows.value = await getOrderRules() } catch { rows.value = [] } finally { loading.value = false }
}

function openCreate() {
  editingId.value = null
  Object.assign(form, blank())
  error.value = ''
  open.value = true
}

function openEdit(rule: OrderRule) {
  editingId.value = rule.ruleId
  Object.assign(form, {
    ruleName: rule.ruleName, ruleType: rule.ruleType, shopId: rule.shopId, channelId: rule.channelId,
    priority: rule.priority, isActive: rule.isActive,
    conditionsJson: rule.conditionsJson, actionsJson: rule.actionsJson,
  })
  error.value = ''
  open.value = true
}

async function submit() {
  error.value = ''
  if (!form.ruleName.trim()) { error.value = '请填写规则名称'; return }
  try {
    JSON.parse(form.conditionsJson)
    JSON.parse(form.actionsJson)
  } catch { error.value = '条件/动作必须是合法 JSON'; return }
  try {
    if (editingId.value != null) await updateOrderRule(editingId.value, { ...form })
    else await createOrderRule({ ...form })
    open.value = false
    await load()
  } catch (e) { error.value = (e as Error).message }
}

async function toggle(rule: OrderRule) {
  await updateOrderRule(rule.ruleId, {
    ruleName: rule.ruleName, ruleType: rule.ruleType, shopId: rule.shopId, channelId: rule.channelId,
    priority: rule.priority, isActive: !rule.isActive,
    conditionsJson: rule.conditionsJson, actionsJson: rule.actionsJson,
  })
  await load()
}

async function remove(rule: OrderRule) {
  if (!window.confirm(`确认删除规则「${rule.ruleName}」？`)) return
  await deleteOrderRule(rule.ruleId)
  await load()
}

function shopName(id: number | null) {
  if (id == null) return '全部店铺'
  return shops.value.find(s => s.shopId === id)?.shopName ?? `#${id}`
}

onMounted(async () => {
  try { shops.value = await getShops() } catch { /* ignore */ }
  await load()
})
</script>

<template>
  <div>
    <PageHeader title="订单规则" sub="合单 / 拆单 / 预售 / 赠品规则配置，按优先级依次执行">
      <template #actions>
        <button v-if="perms.hasPerm('oms:rule:manage')" class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium border-0 cursor-pointer" @click="openCreate"><Plus :size="14" /> 新增规则</button>
      </template>
    </PageHeader>

    <div class="p-5 space-y-3">
      <CustomFilterBar :filter="filter" :fields="ORDER_RULE_FIELDS" :count-matches="filter.countMatches" />
      <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <table class="w-full text-[12px]">
          <thead class="bg-muted text-muted-foreground"><tr>
            <th class="text-left px-4 py-2.5 font-medium">规则名称</th>
            <th class="text-left px-4 py-2.5 font-medium">类型</th>
            <th class="text-left px-4 py-2.5 font-medium">适用范围</th>
            <th class="text-left px-4 py-2.5 font-medium">优先级</th>
            <th class="text-left px-4 py-2.5 font-medium">状态</th>
            <th class="text-right px-4 py-2.5 font-medium">操作</th>
          </tr></thead>
          <tbody>
            <tr v-if="loading"><td colspan="6" class="text-center py-8 text-muted-foreground">加载中...</td></tr>
            <tr v-else-if="filteredRows.length === 0"><td colspan="6" class="text-center py-8 text-muted-foreground">暂无规则</td></tr>
            <tr v-for="r in filteredRows" :key="r.ruleId" class="border-t border-border hover:bg-[var(--subtle)]">
              <td class="px-4 py-2.5 font-medium">{{ r.ruleName }}</td>
              <td class="px-4 py-2.5"><span class="px-2 py-0.5 rounded bg-muted text-muted-foreground">{{ typeLabel[r.ruleType] || r.ruleType }}</span></td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ shopName(r.shopId) }}</td>
              <td class="px-4 py-2.5 font-mono-tnum">{{ r.priority }}</td>
              <td class="px-4 py-2.5">
                <button v-if="perms.hasPerm('oms:rule:manage')" class="px-2 py-0.5 rounded text-[11px] border-0 cursor-pointer" :class="r.isActive ? 'bg-muted text-success' : 'bg-muted text-muted-foreground'" @click="toggle(r)">
                  {{ r.isActive ? '已启用' : '已停用' }}
                </button>
              </td>
              <td class="px-4 py-2.5 text-right">
                <button v-if="perms.hasPerm('oms:rule:manage')" class="p-1 border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-foreground" title="编辑" @click="openEdit(r)"><Pencil :size="14" /></button>
                <button v-if="perms.hasPerm('oms:rule:manage')" class="p-1 border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-danger" title="删除" @click="remove(r)"><Trash2 :size="14" /></button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <Modal :open="open" :title="editingId == null ? '新增订单规则' : '编辑订单规则'" @close="open = false">
      <div class="space-y-3">
        <label class="block text-[12px]">规则名称<input v-model="form.ruleName" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
        <div class="grid grid-cols-2 gap-3">
          <label class="block text-[12px]">规则类型
            <select v-model="form.ruleType" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card">
              <option value="merge">合单</option><option value="split">拆单</option>
              <option value="presale">预售</option><option value="gift">赠品</option>
            </select>
          </label>
          <label class="block text-[12px]">适用店铺
            <select v-model.number="form.shopId" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card">
              <option :value="null">全部店铺</option>
              <option v-for="s in shops" :key="s.shopId" :value="s.shopId">{{ s.shopName }}</option>
            </select>
          </label>
        </div>
        <div class="grid grid-cols-2 gap-3">
          <label class="block text-[12px]">优先级<input v-model.number="form.priority" type="number" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
          <label class="flex items-center gap-2 text-[12px] mt-5"><input v-model="form.isActive" type="checkbox" class="accent-current" /> 启用规则</label>
        </div>
        <label class="block text-[12px]">条件 JSON<textarea v-model="form.conditionsJson" filteredRows="4" class="mt-1 w-full px-2 py-1.5 border border-border rounded bg-card font-mono text-[11px]"></textarea></label>
        <label class="block text-[12px]">动作 JSON<textarea v-model="form.actionsJson" filteredRows="4" class="mt-1 w-full px-2 py-1.5 border border-border rounded bg-card font-mono text-[11px]"></textarea></label>
        <p class="text-[11px] text-muted-foreground">{{ hints }}</p>
        <p v-if="error" class="text-[12px] text-danger">{{ error }}</p>
      </div>
      <template #footer>
        <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="open = false">取消</button>
        <button class="px-3 py-1.5 bg-primary text-primary-foreground rounded text-[12px] cursor-pointer border-0" @click="submit">保存</button>
      </template>
    </Modal>
  </div>
</template>
