<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import Icon from '@/components/Icon.vue'
import {
  evaluateRules,
  fieldOf,
  isCompleteRule,
  normalizeGroup,
  operatorsFor,
  type FilterField,
  type FilterGroup,
  type FilterRule,
  type SavedView,
  type ViewScope,
  type ViewStore,
} from '@/lib/filterRules'
import { useToast } from '@/composables/useToast'

const props = defineProps<{
  open: boolean
  fields: FilterField[]
  pageKey: string
  group: FilterGroup
  store: ViewStore
  previewRows?: Record<string, unknown>[]
  countMatches?: (group: FilterGroup) => Promise<number>
}>()

const emit = defineEmits<{
  'update:open': [value: boolean]
  apply: [group: FilterGroup]
  'views-changed': []
}>()

const { toast } = useToast()
const scope = ref<ViewScope>('personal')
const views = ref<SavedView[]>([])
const draft = ref<FilterGroup>({ logic: 'AND', rules: [] })
const viewName = ref('')
const showSaveInput = ref(false)
const jsonText = ref('')
const jsonOpen = ref(false)
const error = ref('')
const fullCount = ref<number | null>(null)

let previewTimer: ReturnType<typeof setTimeout> | null = null

function freshRule(): FilterRule {
  const field = props.fields[0]
  return {
    id: `r-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`,
    field: field?.key ?? '',
    operator: field ? operatorsFor(field)[0]!.value : 'eq',
    value: null,
    valueTo: null,
  }
}

function reloadViews() {
  views.value = props.store.load(props.pageKey, scope.value)
}

function triggerPreview() {
  if (previewTimer) clearTimeout(previewTimer)
  previewTimer = setTimeout(async () => {
    const normalized = normalizeGroup(draft.value, props.fields)
    if (!props.countMatches) { fullCount.value = null; return }
    try { fullCount.value = await props.countMatches(normalized) }
    catch { fullCount.value = null }
  }, 250)
}

watch(() => props.open, v => {
  if (v) {
    draft.value = { logic: props.group.logic, rules: props.group.rules.map(r => ({ ...r })) }
    scope.value = 'personal'
    viewName.value = ''
    showSaveInput.value = false
    jsonOpen.value = false
    jsonText.value = ''
    error.value = ''
    reloadViews()
    triggerPreview()
  }
})

watch(scope, reloadViews)
watch(draft, () => { if (props.open) triggerPreview() }, { deep: true })

const completeCount = computed(() => draft.value.rules.filter(isCompleteRule).length)

const previewMatched = computed(() => {
  if (!props.previewRows?.length) return null
  return props.previewRows.filter(row => evaluateRules(row, normalizeGroup(draft.value, props.fields), props.fields)).length
})

function addRule() { draft.value.rules.push(freshRule()) }
function removeRule(id: string) { draft.value.rules = draft.value.rules.filter(r => r.id !== id) }

function onFieldChange(rule: FilterRule) {
  const field = fieldOf(rule.field, props.fields)
  const ops = field ? operatorsFor(field) : []
  if (!ops.some(o => o.value === rule.operator)) rule.operator = ops[0]?.value ?? 'eq'
  rule.value = null
  rule.valueTo = null
}

function onOperatorChange(rule: FilterRule) {
  if (rule.operator === 'isEmpty' || rule.operator === 'isNotEmpty') {
    rule.value = null
    rule.valueTo = null
  } else if (rule.operator !== 'between') {
    rule.valueTo = null
  }
}

function apply() {
  emit('apply', normalizeGroup(draft.value, props.fields))
  emit('update:open', false)
}

function reset() {
  draft.value = { logic: 'AND', rules: [] }
  emit('apply', { logic: 'AND', rules: [] })
  emit('update:open', false)
  toast('已重置全部筛选条件')
}

function saveView() {
  const name = viewName.value.trim()
  if (!name) { error.value = '请输入视图名称'; return }
  props.store.create(props.pageKey, scope.value, name, normalizeGroup(draft.value, props.fields))
  viewName.value = ''
  showSaveInput.value = false
  reloadViews()
  emit('views-changed')
  toast(`已保存${scope.value === 'personal' ? '个人' : '团队'}视图「${name}」`, 'success')
}

function applyView(view: SavedView) {
  draft.value = { logic: view.group.logic, rules: view.group.rules.map(r => ({ ...r })) }
  emit('apply', normalizeGroup(draft.value, props.fields))
  emit('update:open', false)
  toast(`已套用视图「${view.name}」`)
}

function deleteView(id: string) {
  props.store.remove(props.pageKey, scope.value, id)
  reloadViews()
  emit('views-changed')
  toast('已删除视图')
}

function exportJson() {
  jsonText.value = JSON.stringify(normalizeGroup(draft.value, props.fields), null, 2)
  jsonOpen.value = true
  error.value = ''
}

function importJson() {
  try {
    const parsed = JSON.parse(jsonText.value)
    if (!parsed || !Array.isArray(parsed.rules)) throw new Error('格式不正确')
    draft.value = normalizeGroup(parsed as FilterGroup, props.fields)
    jsonOpen.value = false
    error.value = ''
    toast('已导入规则 JSON', 'success')
  } catch {
    error.value = 'JSON 解析失败，请检查规则格式'
  }
}
</script>

<template>
  <Teleport to="body">
    <div v-if="open" class="fixed inset-0 z-50 flex justify-end">
      <div class="absolute inset-0 bg-black/30" @click="emit('update:open', false)" />

      <aside class="relative w-[440px] max-w-[92vw] h-full bg-card border-l border-border shadow-2xl flex flex-col">
        <!-- Header -->
        <div class="h-12 px-4 border-b border-border flex items-center gap-2 shrink-0">
          <Icon name="sliders" :size="15" class="text-primary" />
          <div class="text-[13px] font-semibold text-foreground">自定义筛选与个人视图</div>
          <span class="text-[11px] text-muted-foreground">{{ fields.length }} 个可用字段</span>
          <div class="flex-1" />
          <button class="w-7 h-7 flex items-center justify-center rounded-[var(--radius)] text-muted-foreground hover:text-foreground hover:bg-muted cursor-pointer border-0 bg-transparent" @click="emit('update:open', false)">
            <Icon name="x" :size="15" />
          </button>
        </div>

        <div class="flex-1 overflow-y-auto px-4 py-3 space-y-4 scrollbar-thin">
          <!-- Saved views -->
          <section class="space-y-2">
            <div class="flex items-center justify-between">
              <div class="flex items-center gap-1.5 text-[11px] font-medium text-muted-foreground">
                <Icon name="bookmark" :size="12" /> 已保存视图
              </div>
              <div class="flex items-center gap-1 bg-muted rounded-[var(--radius)] p-0.5 text-[10.5px]">
                <button
                  :class="['px-2 py-0.5 rounded-[var(--radius-sm)] cursor-pointer border-0', scope === 'personal' ? 'bg-card text-foreground font-medium shadow-sm' : 'bg-transparent text-muted-foreground']"
                  @click="scope = 'personal'"
                >仅自己</button>
                <button
                  :class="['px-2 py-0.5 rounded-[var(--radius-sm)] cursor-pointer border-0', scope === 'team' ? 'bg-card text-foreground font-medium shadow-sm' : 'bg-transparent text-muted-foreground']"
                  @click="scope = 'team'"
                >团队复用</button>
              </div>
            </div>

            <div v-if="views.length" class="flex flex-wrap gap-1.5">
              <div
                v-for="v in views"
                :key="v.id"
                class="group inline-flex items-center gap-1 h-6 pl-2 pr-1 rounded-[var(--radius)] border border-border bg-subtle text-[11px] text-foreground"
              >
                <button class="cursor-pointer border-0 bg-transparent text-foreground p-0" @click="applyView(v)">{{ v.name }}</button>
                <button class="w-4 h-4 flex items-center justify-center rounded text-muted-foreground hover:text-destructive cursor-pointer border-0 bg-transparent p-0" title="删除视图" @click="deleteView(v.id)">
                  <Icon name="x" :size="10" />
                </button>
              </div>
            </div>
            <div v-else class="text-[11px] text-muted-foreground">暂无{{ scope === 'personal' ? '个人' : '团队' }}视图</div>
            <div v-if="scope === 'team'" class="text-[10.5px] text-muted-foreground">团队视图当前为本机共享，跨设备同步需接入后端视图服务。</div>

            <div class="flex items-center gap-2">
              <template v-if="showSaveInput">
                <input
                  v-model="viewName"
                  placeholder="视图名称"
                  class="h-7 flex-1 px-2 rounded-[var(--radius)] border border-input bg-background text-[11.5px] text-foreground outline-none focus:ring-2 focus:ring-ring"
                  @keyup.enter="saveView"
                />
                <button class="h-7 px-2.5 rounded-[var(--radius)] bg-primary text-primary-foreground text-[11px] cursor-pointer border-0" @click="saveView">保存</button>
                <button class="h-7 px-2 rounded-[var(--radius)] text-[11px] text-muted-foreground cursor-pointer border-0 bg-transparent" @click="showSaveInput = false; viewName = ''">取消</button>
              </template>
              <button
                v-else
                class="h-7 px-2.5 rounded-[var(--radius)] border border-input text-[11px] text-muted-foreground hover:text-foreground hover:bg-muted cursor-pointer bg-transparent inline-flex items-center gap-1"
                @click="showSaveInput = true"
              >
                <Icon name="plus" :size="11" /> 保存当前规则为视图
              </button>
            </div>
          </section>

          <!-- Logic toggle -->
          <section class="space-y-2 pt-2 border-t border-border">
            <div class="flex items-center justify-between">
              <div class="text-[11px] font-medium text-muted-foreground">筛选条件</div>
              <div class="flex items-center gap-1 bg-muted rounded-[var(--radius)] p-0.5 text-[10.5px]">
                <button
                  :class="['px-2 py-0.5 rounded-[var(--radius-sm)] cursor-pointer border-0', draft.logic === 'AND' ? 'bg-card text-foreground font-medium shadow-sm' : 'bg-transparent text-muted-foreground']"
                  @click="draft.logic = 'AND'"
                >全部满足 AND</button>
                <button
                  :class="['px-2 py-0.5 rounded-[var(--radius-sm)] cursor-pointer border-0', draft.logic === 'OR' ? 'bg-card text-foreground font-medium shadow-sm' : 'bg-transparent text-muted-foreground']"
                  @click="draft.logic = 'OR'"
                >满足任一 OR</button>
              </div>
            </div>

            <div v-if="draft.rules.length === 0" class="text-[11.5px] text-muted-foreground py-3 text-center border border-dashed border-border rounded-[var(--radius)]">
              暂无条件，点击下方按钮添加
            </div>

            <div v-for="(rule, idx) in draft.rules" :key="rule.id" class="p-2.5 rounded-[var(--radius)] border border-border bg-subtle space-y-1.5">
              <div class="flex items-center gap-1.5">
                <span class="text-[10px] font-mono text-muted-foreground w-8">{{ idx === 0 ? '当' : draft.logic === 'OR' ? '或' : '且' }}</span>
                <select
                  v-model="rule.field"
                  class="flex-1 h-7 px-2 rounded-[var(--radius)] border border-input bg-card text-[11.5px] text-foreground outline-none"
                  @change="onFieldChange(rule)"
                >
                  <option v-for="f in fields" :key="f.key" :value="f.key">{{ f.label }}</option>
                </select>
                <select
                  v-model="rule.operator"
                  class="w-[92px] h-7 px-1.5 rounded-[var(--radius)] border border-input bg-card text-[11.5px] text-foreground outline-none"
                  @change="onOperatorChange(rule)"
                >
                  <option v-for="op in operatorsFor(fieldOf(rule.field, fields) ?? fields[0]!)" :key="op.value" :value="op.value">{{ op.label }}</option>
                </select>
                <button class="w-7 h-7 flex items-center justify-center rounded text-muted-foreground hover:text-destructive cursor-pointer border-0 bg-transparent" title="删除条件" @click="removeRule(rule.id)">
                  <Icon name="trash" :size="12" />
                </button>
              </div>

              <div v-if="rule.operator !== 'isEmpty' && rule.operator !== 'isNotEmpty'" class="flex items-center gap-1.5 pl-[38px]">
                <template v-if="fieldOf(rule.field, fields)?.type === 'enum'">
                  <select v-model="rule.value" class="flex-1 h-7 px-2 rounded-[var(--radius)] border border-input bg-card text-[11.5px] text-foreground outline-none">
                    <option value="">请选择...</option>
                    <option v-for="o in fieldOf(rule.field, fields)?.options ?? []" :key="o.value" :value="o.value">{{ o.label }}</option>
                  </select>
                </template>
                <template v-else-if="rule.operator === 'between'">
                  <input
                    v-model="rule.value"
                    :type="fieldOf(rule.field, fields)?.type === 'date' ? 'date' : fieldOf(rule.field, fields)?.type === 'number' ? 'number' : 'text'"
                    class="flex-1 min-w-0 h-7 px-2 rounded-[var(--radius)] border border-input bg-card text-[11.5px] text-foreground outline-none"
                    placeholder="起始"
                  />
                  <span class="text-[10.5px] text-muted-foreground">~</span>
                  <input
                    v-model="rule.valueTo"
                    :type="fieldOf(rule.field, fields)?.type === 'date' ? 'date' : fieldOf(rule.field, fields)?.type === 'number' ? 'number' : 'text'"
                    class="flex-1 min-w-0 h-7 px-2 rounded-[var(--radius)] border border-input bg-card text-[11.5px] text-foreground outline-none"
                    placeholder="结束"
                  />
                </template>
                <template v-else>
                  <input
                    v-model="rule.value"
                    :type="fieldOf(rule.field, fields)?.type === 'date' ? 'date' : fieldOf(rule.field, fields)?.type === 'number' ? 'number' : 'text'"
                    class="flex-1 h-7 px-2 rounded-[var(--radius)] border border-input bg-card text-[11.5px] text-foreground outline-none"
                    :placeholder="fieldOf(rule.field, fields)?.type === 'number' ? '输入数值' : '输入内容'"
                  />
                </template>
              </div>
            </div>

            <button
              class="h-7 w-full rounded-[var(--radius)] border border-dashed border-border text-[11.5px] text-primary hover:bg-primary-soft cursor-pointer bg-transparent inline-flex items-center justify-center gap-1"
              @click="addRule"
            >
              <Icon name="plus" :size="12" /> 添加条件
            </button>

            <div class="flex items-center justify-between text-[11px] text-muted-foreground pt-1">
              <span>实时预览：当前 {{ completeCount }} 条有效规则</span>
              <span v-if="fullCount !== null">匹配 <strong class="text-foreground tnum">{{ fullCount }}</strong> 条记录</span>
              <span v-else-if="previewMatched !== null">本页匹配 <strong class="text-foreground">{{ previewMatched }}</strong> / {{ previewRows?.length }} 条</span>
            </div>
          </section>

          <!-- JSON -->
          <section class="pt-2 border-t border-border">
            <div class="flex items-center gap-2">
              <button class="h-7 px-2.5 rounded-[var(--radius)] border border-input text-[11px] text-muted-foreground hover:text-foreground cursor-pointer bg-transparent inline-flex items-center gap-1" @click="exportJson">
                <Icon name="download" :size="11" /> 导出 JSON
              </button>
              <button class="h-7 px-2.5 rounded-[var(--radius)] border border-input text-[11px] text-muted-foreground hover:text-foreground cursor-pointer bg-transparent inline-flex items-center gap-1" @click="jsonOpen = !jsonOpen">
                <Icon name="upload" :size="11" /> 导入 JSON
              </button>
            </div>
            <div v-if="jsonOpen" class="mt-2 space-y-1.5">
              <textarea v-model="jsonText" rows="5" class="w-full p-2 rounded-[var(--radius)] border border-input bg-background font-mono text-[10.5px] text-foreground outline-none" placeholder='{"logic":"AND","rules":[]}' />
              <button class="h-7 px-2.5 rounded-[var(--radius)] bg-primary text-primary-foreground text-[11px] cursor-pointer border-0" @click="importJson">应用 JSON</button>
            </div>
            <div v-if="error" class="text-[11px] text-destructive mt-1">{{ error }}</div>
          </section>
        </div>

        <!-- Footer -->
        <div class="h-14 px-4 border-t border-border flex items-center gap-2 shrink-0">
          <button class="h-8 px-3 rounded-[var(--radius)] border border-input text-[12px] text-muted-foreground hover:text-foreground cursor-pointer bg-transparent" @click="reset">重置</button>
          <div class="flex-1" />
          <button class="h-8 px-4 rounded-[var(--radius)] bg-primary text-primary-foreground text-[12px] font-medium cursor-pointer border-0 hover:brightness-105" @click="apply">完成并查看结果</button>
        </div>
      </aside>
    </div>
  </Teleport>
</template>
