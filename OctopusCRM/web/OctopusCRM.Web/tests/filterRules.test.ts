import test from 'node:test'
import assert from 'node:assert/strict'
import {
  operatorsFor,
  isCompleteRule,
  evaluateRules,
  normalizeGroup,
  describeRule,
  createViewStore,
  type FilterField,
  type FilterGroup,
  type FilterRule,
} from '../src/lib/filterRules.ts'

const FIELDS: FilterField[] = [
  { key: 'quoteCode', label: '报价单编码', type: 'text' },
  { key: 'status', label: '状态', type: 'enum', options: [
    { value: 'draft', label: '草稿' },
    { value: 'active', label: '已激活' },
  ] },
  { key: 'totalAmount', label: '金额', type: 'number' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

const rule = (field: string, operator: FilterRule['operator'], value: FilterRule['value'], valueTo?: FilterRule['valueTo']): FilterRule =>
  ({ id: `r-${Math.random().toString(36).slice(2)}`, field, operator, value, valueTo })

test('operatorsFor 按字段类型返回运算符', () => {
  const textOps = operatorsFor(FIELDS[0]!).map(o => o.value)
  assert.ok(textOps.includes('contains'))
  assert.ok(!textOps.includes('gt'))
  const numOps = operatorsFor(FIELDS[2]!).map(o => o.value)
  assert.ok(numOps.includes('between'))
  assert.ok(!numOps.includes('contains'))
})

test('isCompleteRule 区分需要值的运算符', () => {
  assert.equal(isCompleteRule(rule('status', 'eq', 'draft')), true)
  assert.equal(isCompleteRule(rule('status', 'eq', '')), false)
  assert.equal(isCompleteRule(rule('totalAmount', 'between', 100, 200)), true)
  assert.equal(isCompleteRule(rule('totalAmount', 'between', 100, null)), false)
  assert.equal(isCompleteRule(rule('quoteCode', 'isEmpty', null)), true)
})

test('evaluateRules 支持 AND 组合', () => {
  const group: FilterGroup = {
    logic: 'AND',
    rules: [rule('status', 'eq', 'active'), rule('totalAmount', 'gte', 1000)],
  }
  assert.equal(evaluateRules({ status: 'active', totalAmount: 1200 }, group, FIELDS), true)
  assert.equal(evaluateRules({ status: 'active', totalAmount: 500 }, group, FIELDS), false)
  assert.equal(evaluateRules({ status: 'draft', totalAmount: 1200 }, group, FIELDS), false)
})

test('evaluateRules 支持 OR 组合与空组恒真', () => {
  const group: FilterGroup = {
    logic: 'OR',
    rules: [rule('status', 'eq', 'draft'), rule('totalAmount', 'gt', 5000)],
  }
  assert.equal(evaluateRules({ status: 'draft', totalAmount: 10 }, group, FIELDS), true)
  assert.equal(evaluateRules({ status: 'active', totalAmount: 6000 }, group, FIELDS), true)
  assert.equal(evaluateRules({ status: 'active', totalAmount: 10 }, group, FIELDS), false)
  assert.equal(evaluateRules({}, { logic: 'AND', rules: [] }, FIELDS), true)
})

test('evaluateRules 覆盖文本、数值、区间与空值运算符', () => {
  const cases: [FilterRule, Record<string, unknown>, boolean][] = [
    [rule('quoteCode', 'contains', 'QT-2026'), { quoteCode: 'QT-2026-001' }, true],
    [rule('quoteCode', 'notContains', 'VIP'), { quoteCode: 'QT-2026-001' }, true],
    [rule('status', 'neq', 'closed'), { status: 'draft' }, true],
    [rule('totalAmount', 'lt', 100), { totalAmount: 99 }, true],
    [rule('totalAmount', 'lte', 100), { totalAmount: 100 }, true],
    [rule('totalAmount', 'between', 100, 300), { totalAmount: 200 }, true],
    [rule('totalAmount', 'between', 100, 300), { totalAmount: 301 }, false],
    [rule('createdAt', 'isEmpty', null), { createdAt: '' }, true],
    [rule('createdAt', 'isNotEmpty', null), { createdAt: '2026-12-01' }, true],
  ]
  for (const [r, row, expected] of cases) {
    assert.equal(evaluateRules(row, { logic: 'AND', rules: [r] }, FIELDS), expected, `${r.field} ${r.operator}`)
  }
})

test('evaluateRules 对 neq/notContains 的空值语义与后端一致', () => {
  assert.equal(evaluateRules({ quoteCode: '' }, { logic: 'AND', rules: [rule('quoteCode', 'neq', 'QT-1')] }, FIELDS), true)
  assert.equal(evaluateRules({ quoteCode: '' }, { logic: 'AND', rules: [rule('quoteCode', 'notContains', 'VIP')] }, FIELDS), true)
  assert.equal(evaluateRules({ quoteCode: 'QT-1' }, { logic: 'AND', rules: [rule('quoteCode', 'neq', 'QT-1')] }, FIELDS), false)
})

test('evaluateRules 对日期 eq 按天比较', () => {
  assert.equal(evaluateRules({ createdAt: '2026-12-01T14:35:00Z' }, { logic: 'AND', rules: [rule('createdAt', 'eq', '2026-12-01')] }, FIELDS), true)
  assert.equal(evaluateRules({ createdAt: '2026-12-02T14:35:00Z' }, { logic: 'AND', rules: [rule('createdAt', 'eq', '2026-12-01')] }, FIELDS), false)
})

test('normalizeGroup 剔除白名单外的字段与不合法运算符', () => {
  const group: FilterGroup = {
    logic: 'AND',
    rules: [
      rule('status', 'eq', 'draft'),
      rule('secretField', 'eq', 'x'),
      rule('totalAmount', 'contains', 'abc'),
    ],
  }
  const normalized = normalizeGroup(group, FIELDS)
  assert.equal(normalized.rules.length, 1)
  assert.equal(normalized.rules[0]?.field, 'status')
})

test('describeRule 输出可读中文描述', () => {
  assert.equal(describeRule(rule('status', 'eq', 'draft'), FIELDS), '状态 等于 草稿')
  assert.equal(describeRule(rule('totalAmount', 'between', 100, 300), FIELDS), '金额 介于 100 ~ 300')
})

test('createViewStore 按页面与作用域存取视图', () => {
  const mem = new Map<string, string>()
  const storage = {
    getItem: (k: string) => mem.get(k) ?? null,
    setItem: (k: string, v: string) => { mem.set(k, v) },
  }
  const store = createViewStore(storage)
  const group: FilterGroup = { logic: 'AND', rules: [rule('status', 'eq', 'active')] }
  const created = store.create('crm-quote', 'personal', '待审批', group)
  assert.equal(store.load('crm-quote', 'personal').length, 1)
  assert.equal(store.load('crm-quote', 'team').length, 0)
  assert.equal(store.load('crm-inquiry', 'personal').length, 0)
  store.remove('crm-quote', 'personal', created.id)
  assert.equal(store.load('crm-quote', 'personal').length, 0)

  const alice = createViewStore(storage, 'alice')
  const bob = createViewStore(storage, 'bob')
  alice.create('crm-quote', 'personal', 'Alice 视图', group)
  assert.equal(alice.load('crm-quote', 'personal').length, 1)
  assert.equal(bob.load('crm-quote', 'personal').length, 0)
  assert.equal(createViewStore(storage).load('crm-quote', 'team').length, 0)
})
