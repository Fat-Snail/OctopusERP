<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { useRoute } from 'vue-router'
import OrderLockLedger from '@/components/app/OrderLockLedger.vue'
import { Plus, Pencil, Trash2, RefreshCw, Send, History } from '@lucide/vue'
import PageHeader from '@/components/app/PageHeader.vue'
import CustomFilterBar from '@/components/app/CustomFilterBar.vue'
import { useLocalCustomFilter } from '@/composables/useLocalCustomFilter'
import { INVENTORY_RULE_FIELDS, INVENTORY_STOCK_FIELDS, INVENTORY_EVENT_FIELDS } from '@/lib/omsFilterFields'
import Modal from '@/components/ui/Modal.vue'
import { useOmsPermsStore } from '@/store/modules/omsPerms'

// 库存分配规则、库存账写入、WMS 库存应用全部走 oms:inventory:manage。
const perms = useOmsPermsStore()
import {
  getInventoryRules, createInventoryRule, updateInventoryRule, deleteInventoryRule,
  getInventoryAudit, getInventoryStocks, upsertInventoryStock, applyWmsStock, pushChannelStock,
  getInventorySyncEvents, retryInventorySyncEvent,
  getShops, type InventoryRule, type InventoryRuleInput, type InventoryStock,
  type InventoryAudit, type InventorySyncEvent, type Shop,
} from '@/api'

const route = useRoute()
const tab = ref<'rules' | 'stocks' | 'events' | 'locks'>(
  route.query.tab === 'locks' ? 'locks' : 'rules'
)
const rows = ref<InventoryRule[]>([])
const stocks = ref<InventoryStock[]>([])
const events = ref<InventorySyncEvent[]>([])

const { filteredRows: filteredRules, ...ruleFilter } = useLocalCustomFilter({ rows: rows, fields: INVENTORY_RULE_FIELDS, pageKey: 'oms-inventory-rules', tabPath: '/inventory' })
const { filteredRows: filteredStocks, ...stockFilter } = useLocalCustomFilter({ rows: stocks, fields: INVENTORY_STOCK_FIELDS, pageKey: 'oms-inventory-stocks', tabPath: '/inventory' })
const { filteredRows: filteredEvents, ...eventFilter } = useLocalCustomFilter({ rows: events, fields: INVENTORY_EVENT_FIELDS, pageKey: 'oms-inventory-events', tabPath: '/inventory' })
const shops = ref<Shop[]>([])
const loading = ref(false)
const open = ref(false)
const editingId = ref<number | null>(null)
const error = ref('')
const notice = ref('')
const auditRows = ref<InventoryAudit[]>([])
const auditOpen = ref(false)
const skuFilter = ref('')
const pushing = ref(false)

const blank = (): InventoryRuleInput => ({
  ruleName: '', ruleType: 'allocate', shopId: null, channelId: null,
  priority: 100, isActive: true, conditionsJson: '{"skuCodes":[]}',
  actionsJson: '{"warehousePriority":["WH-HZ"],"allowMultiWarehouse":true,"shortageStrategy":"presale"}',
  remark: null,
})
const form = reactive<InventoryRuleInput>(blank())

const stockForm = reactive({
  channelSkuCode: '', plmProductId: null as number | null, warehouseCode: '',
  availableQty: 0, lockedQty: 0,
})
const wmsForm = reactive({ channelSkuCode: '', warehouseCode: '', availableQty: 0, plmProductId: null as number | null })
const pushShopId = ref<number | null>(null)

const typeLabel: Record<string, string> = { allocate: '库存分配', sync: '同步回写' }

const hints = computed(() => {
  switch (form.ruleType) {
    case 'allocate': return '条件：skuCodes: ["SKU1"]；动作：warehousePriority: ["WH-HZ","WH-SH"]、allowMultiWarehouse、shortageStrategy: presale/block'
    case 'sync': return '动作：warehousePriority 指定参与汇总的仓库；未配置时汇总全部仓库'
    default: return ''
  }
})

async function loadRules() {
  loading.value = true
  try { rows.value = await getInventoryRules() } catch { rows.value = [] } finally { loading.value = false }
}

async function loadStocks() {
  loading.value = true
  try { stocks.value = await getInventoryStocks(skuFilter.value || undefined) } catch { stocks.value = [] } finally { loading.value = false }
}

async function loadEvents() {
  loading.value = true
  try { events.value = await getInventorySyncEvents() } catch { events.value = [] } finally { loading.value = false }
}

async function retryEvent(id: number) {
  notice.value = ''
  try {
    const ok = await retryInventorySyncEvent(id)
    notice.value = ok ? '重试成功' : '重试失败，请查看错误信息'
  } catch (e) { notice.value = (e as Error).message }
  await loadEvents()
}

function openCreate() {
  editingId.value = null
  Object.assign(form, blank())
  error.value = ''
  open.value = true
}

function openEdit(rule: InventoryRule) {
  editingId.value = rule.ruleId
  Object.assign(form, {
    ruleName: rule.ruleName, ruleType: rule.ruleType, shopId: rule.shopId, channelId: rule.channelId,
    priority: rule.priority, isActive: rule.isActive,
    conditionsJson: rule.conditionsJson, actionsJson: rule.actionsJson, remark: rule.remark,
  })
  error.value = ''
  open.value = true
}

async function submit() {
  error.value = ''
  if (!form.ruleName.trim()) { error.value = '请填写规则名称'; return }
  try { JSON.parse(form.conditionsJson); JSON.parse(form.actionsJson) }
  catch { error.value = '条件/动作必须是合法 JSON'; return }
  try {
    if (editingId.value != null) await updateInventoryRule(editingId.value, { ...form })
    else await createInventoryRule({ ...form })
    open.value = false
    await loadRules()
  } catch (e) { error.value = (e as Error).message }
}

async function toggle(rule: InventoryRule) {
  await updateInventoryRule(rule.ruleId, {
    ruleName: rule.ruleName, ruleType: rule.ruleType, shopId: rule.shopId, channelId: rule.channelId,
    priority: rule.priority, isActive: !rule.isActive,
    conditionsJson: rule.conditionsJson, actionsJson: rule.actionsJson, remark: rule.remark,
  })
  await loadRules()
}

async function remove(rule: InventoryRule) {
  if (!window.confirm(`确认删除规则「${rule.ruleName}」？`)) return
  await deleteInventoryRule(rule.ruleId)
  await loadRules()
}

async function showAudit(rule: InventoryRule) {
  auditRows.value = await getInventoryAudit(rule.ruleId)
  auditOpen.value = true
}

async function saveStock() {
  notice.value = ''
  if (!stockForm.channelSkuCode.trim() || !stockForm.warehouseCode.trim()) {
    notice.value = '请填写 SKU 与仓库编码'; return
  }
  await upsertInventoryStock({ ...stockForm })
  await loadStocks()
}

async function applyWms() {
  notice.value = ''
  if (!wmsForm.channelSkuCode.trim() || !wmsForm.warehouseCode.trim()) {
    notice.value = '请填写 SKU 与仓库编码'; return
  }
  await applyWmsStock({ ...wmsForm })
  await loadStocks()
}

async function pushStock() {
  if (pushShopId.value == null) { notice.value = '请选择店铺'; return }
  pushing.value = true
  notice.value = ''
  try {
    const result = await pushChannelStock(pushShopId.value, skuFilter.value ? [skuFilter.value] : undefined)
    notice.value = result.length === 0 ? '无可回写库存' : `已回写 ${result.filter(x => x.success).length}/${result.length} 个 SKU`
  } catch (e) { notice.value = (e as Error).message } finally { pushing.value = false }
}

function shopName(id: number | null) {
  if (id == null) return '全部店铺'
  return shops.value.find(s => s.shopId === id)?.shopName ?? `#${id}`
}

onMounted(async () => {
  try { shops.value = await getShops() } catch { /* ignore */ }
  await loadRules()
  await loadStocks()
})
</script>

<template>
  <div>
    <PageHeader title="库存规则与库存账" sub="FR-05 库存分配、超卖拦截、WMS 反向同步与渠道库存回写">
      <template #actions>
        <div class="flex gap-2">
          <button v-if="tab === 'rules' && perms.hasPerm('oms:inventory:manage')" class="flex items-center gap-1.5 h-8 px-3 bg-primary text-primary-foreground rounded-[var(--radius)] text-[12px] font-medium border-0 cursor-pointer" @click="openCreate"><Plus :size="14" /> 新增规则</button>
        </div>
      </template>
    </PageHeader>

    <div class="p-5 space-y-4">
      <div class="flex gap-1 border-b border-border">
        <button class="px-4 py-2 text-[12px] border-0 bg-transparent cursor-pointer" :class="tab === 'rules' ? 'text-primary border-b-2 border-primary' : 'text-muted-foreground'" @click="tab='rules'">分配 / 同步规则</button>
        <button class="px-4 py-2 text-[12px] border-0 bg-transparent cursor-pointer" :class="tab === 'stocks' ? 'text-primary border-b-2 border-primary' : 'text-muted-foreground'" @click="tab='stocks'">库存账与同步</button>
        <button class="px-4 py-2 text-[12px] border-0 bg-transparent cursor-pointer" :class="tab === 'events' ? 'text-primary border-b-2 border-primary' : 'text-muted-foreground'" @click="tab='events'; loadEvents()">回写事件</button>
        <button class="px-4 py-2 text-[12px] border-0 bg-transparent cursor-pointer" :class="tab === 'locks' ? 'text-primary border-b-2 border-primary' : 'text-muted-foreground'" @click="tab='locks'">锁库台账</button>
      </div>

      <OrderLockLedger v-if="tab === 'locks'" />

      <p v-if="notice" class="text-[12px] text-primary">{{ notice }}</p>

      <CustomFilterBar v-if="tab === 'rules'" :filter="ruleFilter" :fields="INVENTORY_RULE_FIELDS" :count-matches="ruleFilter.countMatches" />
      <!-- 规则列表 -->
      <div v-if="tab === 'rules'" class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
        <table class="w-full text-[12px]">
          <thead class="bg-muted text-muted-foreground"><tr>
            <th class="text-left px-4 py-2.5 font-medium">规则名称</th>
            <th class="text-left px-4 py-2.5 font-medium">类型</th>
            <th class="text-left px-4 py-2.5 font-medium">适用范围</th>
            <th class="text-left px-4 py-2.5 font-medium">优先级</th>
            <th class="text-left px-4 py-2.5 font-medium">版本</th>
            <th class="text-left px-4 py-2.5 font-medium">状态</th>
            <th class="text-right px-4 py-2.5 font-medium">操作</th>
          </tr></thead>
          <tbody>
            <tr v-if="loading"><td colspan="7" class="text-center py-8 text-muted-foreground">加载中...</td></tr>
            <tr v-else-if="filteredRules.length === 0"><td colspan="7" class="text-center py-8 text-muted-foreground">暂无规则</td></tr>
            <tr v-for="r in filteredRules" :key="r.ruleId" class="border-t border-border hover:bg-[var(--subtle)]">
              <td class="px-4 py-2.5 font-medium">{{ r.ruleName }}</td>
              <td class="px-4 py-2.5"><span class="px-2 py-0.5 rounded bg-muted text-muted-foreground">{{ typeLabel[r.ruleType] || r.ruleType }}</span></td>
              <td class="px-4 py-2.5 text-muted-foreground">{{ shopName(r.shopId) }}</td>
              <td class="px-4 py-2.5 font-mono-tnum">{{ r.priority }}</td>
              <td class="px-4 py-2.5 font-mono-tnum">v{{ r.version }}</td>
              <td class="px-4 py-2.5">
                <button v-if="perms.hasPerm('oms:inventory:manage')" class="px-2 py-0.5 rounded text-[11px] border-0 cursor-pointer" :class="r.isActive ? 'bg-muted text-success' : 'bg-muted text-muted-foreground'" @click="toggle(r)">
                  {{ r.isActive ? '已启用' : '已停用' }}
                </button>
              </td>
              <td class="px-4 py-2.5 text-right whitespace-nowrap">
                <button class="p-1 border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-foreground" title="审计记录" @click="showAudit(r)"><History :size="14" /></button>
                <button v-if="perms.hasPerm('oms:inventory:manage')" class="p-1 border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-foreground" title="编辑" @click="openEdit(r)"><Pencil :size="14" /></button>
                <button v-if="perms.hasPerm('oms:inventory:manage')" class="p-1 border-0 bg-transparent cursor-pointer text-muted-foreground hover:text-danger" title="删除" @click="remove(r)"><Trash2 :size="14" /></button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- 库存账 -->
      <div v-else-if="tab === 'stocks'" class="space-y-4">
      <CustomFilterBar :filter="stockFilter" :fields="INVENTORY_STOCK_FIELDS" :count-matches="stockFilter.countMatches" />
        <div class="bg-card border border-border rounded-[var(--radius-lg)] p-4 grid grid-cols-1 md:grid-cols-3 gap-3">
          <div class="space-y-2">
            <p class="text-[12px] font-medium">手工调整库存</p>
            <input v-model="stockForm.channelSkuCode" placeholder="SKU" class="w-full h-8 px-2 border border-border rounded bg-card text-[12px]" />
            <input v-model="stockForm.warehouseCode" placeholder="仓库编码" class="w-full h-8 px-2 border border-border rounded bg-card text-[12px]" />
            <div class="flex gap-2">
              <input v-model.number="stockForm.availableQty" type="number" placeholder="可售" class="w-full h-8 px-2 border border-border rounded bg-card text-[12px]" />
              <input v-model.number="stockForm.lockedQty" type="number" placeholder="锁定" class="w-full h-8 px-2 border border-border rounded bg-card text-[12px]" />
            </div>
            <button v-if="perms.hasPerm('oms:inventory:manage')" class="px-3 py-1.5 bg-primary text-primary-foreground rounded text-[12px] border-0 cursor-pointer" @click="saveStock">保存库存</button>
          </div>
          <div class="space-y-2">
            <p class="text-[12px] font-medium">WMS 库存回写</p>
            <input v-model="wmsForm.channelSkuCode" placeholder="SKU" class="w-full h-8 px-2 border border-border rounded bg-card text-[12px]" />
            <input v-model="wmsForm.warehouseCode" placeholder="仓库编码" class="w-full h-8 px-2 border border-border rounded bg-card text-[12px]" />
            <input v-model.number="wmsForm.availableQty" type="number" placeholder="WMS 可售数量" class="w-full h-8 px-2 border border-border rounded bg-card text-[12px]" />
            <button v-if="perms.hasPerm('oms:inventory:manage')" class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="applyWms"><RefreshCw :size="12" class="inline" /> 应用 WMS 库存</button>
          </div>
          <div class="space-y-2">
            <p class="text-[12px] font-medium">渠道库存回写</p>
            <select v-model="pushShopId" class="w-full h-8 px-2 border border-border rounded bg-card text-[12px]">
              <option :value="null">选择店铺</option>
              <option v-for="s in shops" :key="s.shopId" :value="s.shopId">{{ s.shopName }}</option>
            </select>
            <input v-model="skuFilter" placeholder="SKU 过滤（可选）" class="w-full h-8 px-2 border border-border rounded bg-card text-[12px]" />
            <button :disabled="pushing" class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card disabled:opacity-50" @click="pushStock"><Send :size="12" class="inline" /> {{ pushing ? '回写中...' : '回写渠道' }}</button>
          </div>
        </div>

        <div class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden">
          <div class="p-3 border-b border-border flex items-center gap-2">
            <input v-model="skuFilter" placeholder="按 SKU 过滤" class="h-8 px-2 border border-border rounded bg-card text-[12px] w-64" />
            <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="loadStocks">查询</button>
          </div>
          <table class="w-full text-[12px]">
            <thead class="bg-muted text-muted-foreground"><tr>
              <th class="text-left px-4 py-2.5 font-medium">SKU</th>
              <th class="text-left px-4 py-2.5 font-medium">仓库</th>
              <th class="text-left px-4 py-2.5 font-medium">可售</th>
              <th class="text-left px-4 py-2.5 font-medium">锁定</th>
              <th class="text-left px-4 py-2.5 font-medium">更新时间</th>
            </tr></thead>
            <tbody>
              <tr v-if="loading"><td colspan="5" class="text-center py-8 text-muted-foreground">加载中...</td></tr>
              <tr v-else-if="filteredStocks.length === 0"><td colspan="5" class="text-center py-8 text-muted-foreground">暂无库存数据</td></tr>
              <tr v-for="s in filteredStocks" :key="s.stockId" class="border-t border-border hover:bg-[var(--subtle)]">
                <td class="px-4 py-2.5 font-mono">{{ s.channelSkuCode }}</td>
                <td class="px-4 py-2.5">{{ s.warehouseCode }}</td>
                <td class="px-4 py-2.5 font-mono-tnum">{{ s.availableQty }}</td>
                <td class="px-4 py-2.5 font-mono-tnum">{{ s.lockedQty }}</td>
                <td class="px-4 py-2.5 text-muted-foreground">{{ s.updatedAt }}</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <!-- 回写事件 -->
      <div v-else class="bg-card border border-border rounded-[var(--radius-lg)] overflow-hidden p-3 space-y-3">
      <CustomFilterBar :filter="eventFilter" :fields="INVENTORY_EVENT_FIELDS" :count-matches="eventFilter.countMatches" />
        <div class="p-3 border-b border-border flex items-center gap-2">
          <span class="text-[12px] text-muted-foreground">渠道库存回写事件（失败自动重试，连续 3 次失败告警）</span>
          <button class="ml-auto px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="loadEvents">刷新</button>
        </div>
        <table class="w-full text-[12px]">
          <thead class="bg-muted text-muted-foreground"><tr>
            <th class="text-left px-4 py-2.5 font-medium">事件</th>
            <th class="text-left px-4 py-2.5 font-medium">店铺</th>
            <th class="text-left px-4 py-2.5 font-medium">SKU</th>
            <th class="text-left px-4 py-2.5 font-medium">数量</th>
            <th class="text-left px-4 py-2.5 font-medium">状态</th>
            <th class="text-left px-4 py-2.5 font-medium">重试</th>
            <th class="text-left px-4 py-2.5 font-medium">错误</th>
            <th class="text-right px-4 py-2.5 font-medium">操作</th>
          </tr></thead>
          <tbody>
            <tr v-if="loading"><td colspan="8" class="text-center py-8 text-muted-foreground">加载中...</td></tr>
            <tr v-else-if="filteredEvents.length === 0"><td colspan="8" class="text-center py-8 text-muted-foreground">暂无回写事件</td></tr>
            <tr v-for="e in filteredEvents" :key="e.eventId" class="border-t border-border hover:bg-[var(--subtle)]">
              <td class="px-4 py-2.5 font-mono-tnum">#{{ e.eventId }}</td>
              <td class="px-4 py-2.5">#{{ e.shopId }}</td>
              <td class="px-4 py-2.5 font-mono">{{ e.channelSkuCode }}</td>
              <td class="px-4 py-2.5 font-mono-tnum">{{ e.quantity }}</td>
              <td class="px-4 py-2.5">
                <span class="px-2 py-0.5 rounded text-[11px]" :class="e.status === 'success' ? 'bg-muted text-success' : e.status === 'manual_action' ? 'bg-muted text-danger' : 'bg-muted text-muted-foreground'">{{ e.status }}</span>
              </td>
              <td class="px-4 py-2.5 font-mono-tnum">{{ e.retryCount }}</td>
              <td class="px-4 py-2.5 text-muted-foreground max-w-[240px] truncate" :title="e.errorMessage || ''">{{ e.errorMessage || '—' }}</td>
              <td class="px-4 py-2.5 text-right">
                <button v-if="e.status !== 'success'" class="px-2 py-0.5 rounded text-[11px] border border-border bg-card cursor-pointer" @click="retryEvent(e.eventId)">重试</button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <Modal :open="open" :title="editingId == null ? '新增库存规则' : '编辑库存规则'" @close="open = false">
      <div class="space-y-3">
        <label class="block text-[12px]">规则名称<input v-model="form.ruleName" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
        <div class="grid grid-cols-2 gap-3">
          <label class="block text-[12px]">规则类型
            <select v-model="form.ruleType" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card">
              <option value="allocate">库存分配</option><option value="sync">同步回写</option>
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
        <label class="block text-[12px]">条件 JSON<textarea v-model="form.conditionsJson" rows="3" class="mt-1 w-full px-2 py-1.5 border border-border rounded bg-card font-mono text-[11px]"></textarea></label>
        <label class="block text-[12px]">动作 JSON<textarea v-model="form.actionsJson" rows="4" class="mt-1 w-full px-2 py-1.5 border border-border rounded bg-card font-mono text-[11px]"></textarea></label>
        <label class="block text-[12px]">备注<input v-model="form.remark" class="mt-1 w-full h-8 px-2 border border-border rounded bg-card" /></label>
        <p class="text-[11px] text-muted-foreground">{{ hints }}</p>
        <p v-if="error" class="text-[12px] text-danger">{{ error }}</p>
      </div>
      <template #footer>
        <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="open = false">取消</button>
        <button class="px-3 py-1.5 bg-primary text-primary-foreground rounded text-[12px] cursor-pointer border-0" @click="submit">保存</button>
      </template>
    </Modal>

    <Modal :open="auditOpen" title="规则变更审计" @close="auditOpen = false">
      <div class="space-y-2 max-h-[60vh] overflow-auto">
        <div v-for="a in auditRows" :key="a.auditId" class="border border-border rounded p-2 text-[11px]">
          <div class="flex justify-between text-muted-foreground"><span>{{ a.action }} · v{{ a.version }} · {{ a.operator }}</span><span>{{ a.createdAt }}</span></div>
          <pre class="mt-1 whitespace-pre-wrap break-all">{{ a.snapshotJson }}</pre>
        </div>
        <p v-if="auditRows.length === 0" class="text-[12px] text-muted-foreground">暂无审计记录</p>
      </div>
      <template #footer>
        <button class="px-3 py-1.5 border border-border rounded text-[12px] cursor-pointer bg-card" @click="auditOpen = false">关闭</button>
      </template>
    </Modal>
  </div>
</template>
