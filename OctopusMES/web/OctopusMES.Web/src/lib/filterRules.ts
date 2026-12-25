export type FilterOperator =
  | 'eq' | 'neq' | 'contains' | 'notContains'
  | 'gt' | 'gte' | 'lt' | 'lte' | 'between' | 'isEmpty' | 'isNotEmpty'

export type FieldType = 'text' | 'number' | 'enum' | 'date'
export type ViewScope = 'personal' | 'team'

export interface FilterField {
  key: string
  label: string
  type: FieldType
  options?: { value: string; label: string }[]
  operators?: FilterOperator[]
}

export interface FilterRule {
  id: string
  field: string
  operator: FilterOperator
  value: string | number | null
  valueTo?: string | number | null
}

export interface FilterGroup {
  logic: 'AND' | 'OR'
  rules: FilterRule[]
}

export interface SavedView {
  id: string
  name: string
  scope: ViewScope
  pageKey: string
  group: FilterGroup
  createdAt: string
  updatedAt: string
}

export const OPERATORS: { value: FilterOperator; label: string; types: FieldType[] }[] = [
  { value: 'eq', label: '等于', types: ['text', 'number', 'enum', 'date'] },
  { value: 'neq', label: '不等于', types: ['text', 'number', 'enum', 'date'] },
  { value: 'contains', label: '包含', types: ['text'] },
  { value: 'notContains', label: '不包含', types: ['text'] },
  { value: 'gt', label: '大于', types: ['number', 'date'] },
  { value: 'gte', label: '大于等于', types: ['number', 'date'] },
  { value: 'lt', label: '小于', types: ['number', 'date'] },
  { value: 'lte', label: '小于等于', types: ['number', 'date'] },
  { value: 'between', label: '介于', types: ['number', 'date'] },
  { value: 'isEmpty', label: '为空', types: ['text', 'number', 'enum', 'date'] },
  { value: 'isNotEmpty', label: '不为空', types: ['text', 'number', 'enum', 'date'] },
]

export function operatorsFor(field: FilterField) {
  if (field.operators) return OPERATORS.filter(o => field.operators!.includes(o.value))
  return OPERATORS.filter(o => o.types.includes(field.type))
}

export function fieldOf(key: string, fields: FilterField[]): FilterField | undefined {
  return fields.find(f => f.key === key)
}

function hasValue(v: unknown): boolean {
  return v !== null && v !== undefined && String(v).trim() !== ''
}

export function isCompleteRule(rule: FilterRule): boolean {
  if (rule.operator === 'isEmpty' || rule.operator === 'isNotEmpty') return true
  if (!hasValue(rule.value)) return false
  if (rule.operator === 'between') return hasValue(rule.valueTo)
  return true
}

function normalizeScalar(v: unknown): string {
  return v === null || v === undefined ? '' : String(v).trim()
}

function compareValues(raw: unknown, target: FilterRule['value'], operator: FilterOperator, field: FilterField): boolean {
  const a = normalizeScalar(raw)
  const b = normalizeScalar(target)
  if (operator === 'contains') return a.toLowerCase().includes(b.toLowerCase())
  if (operator === 'notContains') return !a.toLowerCase().includes(b.toLowerCase())

  if (field.type === 'number') {
    const na = Number(a), nb = Number(b)
    if (Number.isNaN(na) || Number.isNaN(nb)) return false
    if (operator === 'eq') return na === nb
    if (operator === 'neq') return na !== nb
    if (operator === 'gt') return na > nb
    if (operator === 'gte') return na >= nb
    if (operator === 'lt') return na < nb
    if (operator === 'lte') return na <= nb
  }

  // 日期按天比较，与后端 eq/neq 的整天区间语义一致
  if (field.type === 'date') {
    const da = a.slice(0, 10), db = b.slice(0, 10)
    if (operator === 'eq') return da === db
    if (operator === 'neq') return da !== db
    if (operator === 'gt') return da > db
    if (operator === 'gte') return da >= db
    if (operator === 'lt') return da < db
    if (operator === 'lte') return da <= db
  }

  // text / enum: 字典序比较
  if (operator === 'eq') return a === b
  if (operator === 'neq') return a !== b
  if (operator === 'gt') return a > b
  if (operator === 'gte') return a >= b
  if (operator === 'lt') return a < b
  if (operator === 'lte') return a <= b
  return false
}

function evaluateRule(row: Record<string, unknown>, rule: FilterRule, fields: FilterField[]): boolean {
  const field = fieldOf(rule.field, fields)
  if (!field || !isCompleteRule(rule)) return true
  const raw = row[rule.field]
  const empty = !hasValue(raw)
  if (rule.operator === 'isEmpty') return empty
  if (rule.operator === 'isNotEmpty') return !empty
  if (empty) return rule.operator === 'neq' || rule.operator === 'notContains'
  if (rule.operator === 'between') {
    const a = field.type === 'number' ? Number(raw) : normalizeScalar(raw)
    const lo = field.type === 'number' ? Number(rule.value) : normalizeScalar(rule.value)
    const hi = field.type === 'number' ? Number(rule.valueTo) : normalizeScalar(rule.valueTo)
    if (field.type === 'number' && (Number.isNaN(a) || Number.isNaN(lo) || Number.isNaN(hi))) return false
    return (a as number | string) >= (lo as number | string) && (a as number | string) <= (hi as number | string)
  }
  return compareValues(raw, rule.value, rule.operator, field)
}

export function evaluateRules(row: Record<string, unknown>, group: FilterGroup, fields: FilterField[]): boolean {
  const active = group.rules.filter(r => isCompleteRule(r) && fieldOf(r.field, fields))
  if (active.length === 0) return true
  return group.logic === 'OR'
    ? active.some(r => evaluateRule(row, r, fields))
    : active.every(r => evaluateRule(row, r, fields))
}

export function normalizeGroup(group: FilterGroup, fields: FilterField[]): FilterGroup {
  const allowed = new Set(fields.map(f => f.key))
  return {
    logic: group.logic === 'OR' ? 'OR' : 'AND',
    rules: group.rules
      .filter(r => allowed.has(r.field) && operatorsFor(fieldOf(r.field, fields)!).some(o => o.value === r.operator))
      .filter(isCompleteRule)
      .map(r => ({ id: r.id, field: r.field, operator: r.operator, value: r.value, valueTo: r.valueTo })),
  }
}

export function describeRule(rule: FilterRule, fields: FilterField[]): string {
  const field = fieldOf(rule.field, fields)
  const label = field?.label ?? rule.field
  const op = OPERATORS.find(o => o.value === rule.operator)?.label ?? rule.operator
  const val = (v: FilterRule['value'] | FilterRule['valueTo']) => {
    if (v === null || v === undefined || v === '') return '?'
    return field?.options?.find(o => o.value === String(v))?.label ?? String(v)
  }
  if (rule.operator === 'isEmpty' || rule.operator === 'isNotEmpty') return `${label} ${op}`
  if (rule.operator === 'between') return `${label} ${op} ${val(rule.value)} ~ ${val(rule.valueTo)}`
  return `${label} ${op} ${val(rule.value)}`
}

function newId(): string {
  return typeof crypto !== 'undefined' && 'randomUUID' in crypto
    ? crypto.randomUUID()
    : `v-${Date.now()}-${Math.random().toString(36).slice(2)}`
}

export interface ViewStore {
  load(pageKey: string, scope: ViewScope): SavedView[]
  create(pageKey: string, scope: ViewScope, name: string, group: FilterGroup): SavedView
  update(pageKey: string, scope: ViewScope, id: string, group: FilterGroup): SavedView | null
  remove(pageKey: string, scope: ViewScope, id: string): void
}

export function createViewStore(
  storage: Pick<Storage, 'getItem' | 'setItem'>,
  userKey = ''
): ViewStore {
  const keyOf = (pageKey: string, scope: ViewScope) =>
    `octopus:views:${pageKey}:${scope}` + (scope === 'personal' ? `:${userKey}` : '')
  const read = (pageKey: string, scope: ViewScope): SavedView[] => {
    try {
      const raw = storage.getItem(keyOf(pageKey, scope))
      if (!raw) return []
      const parsed = JSON.parse(raw)
      return Array.isArray(parsed) ? parsed : []
    } catch {
      return []
    }
  }
  const write = (pageKey: string, scope: ViewScope, views: SavedView[]) => {
    storage.setItem(keyOf(pageKey, scope), JSON.stringify(views))
  }
  return {
    load: read,
    create(pageKey, scope, name, group) {
      const now = new Date().toISOString()
      const view: SavedView = { id: newId(), name, scope, pageKey, group, createdAt: now, updatedAt: now }
      write(pageKey, scope, [...read(pageKey, scope), view])
      return view
    },
    update(pageKey, scope, id, group) {
      const views = read(pageKey, scope)
      const idx = views.findIndex(v => v.id === id)
      if (idx < 0) return null
      const updated = { ...views[idx]!, group, updatedAt: new Date().toISOString() }
      views[idx] = updated
      write(pageKey, scope, views)
      return updated
    },
    remove(pageKey, scope, id) {
      write(pageKey, scope, read(pageKey, scope).filter(v => v.id !== id))
    },
  }
}
