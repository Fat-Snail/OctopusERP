import type { FilterField } from '@/lib/filterRules'

const boolOptions = [{ value: 'true', label: '是' }, { value: 'false', label: '否' }]

/** 凭证管理（后端白名单动态条件，字段与 FinFilterSpecs.Vouchers 对齐） */
export const VOUCHER_FIELDS: FilterField[] = [
  { key: 'voucherNo', label: '凭证号', type: 'text' },
  { key: 'voucherType', label: '凭证类型', type: 'text' },
  { key: 'summary', label: '摘要', type: 'text' },
  { key: 'status', label: '状态', type: 'enum', options: [
    { value: 'draft', label: '草稿' }, { value: 'posted', label: '已过账' }, { value: 'void', label: '已作废' },
  ] },
  { key: 'source', label: '来源', type: 'enum', options: [
    { value: 'manual', label: '手工' }, { value: 'oa', label: 'OA' }, { value: 'mes', label: 'MES' },
    { value: 'crm', label: 'CRM' }, { value: 'hrm', label: 'HRM' },
  ] },
  { key: 'sourceRef', label: '源单号', type: 'text' },
  { key: 'periodId', label: '期间 ID', type: 'number' },
  { key: 'totalDebit', label: '借方金额', type: 'number' },
  { key: 'totalCredit', label: '贷方金额', type: 'number' },
  { key: 'voucherDate', label: '凭证日期', type: 'date' },
  { key: 'postedAt', label: '过账日期', type: 'date' },
  { key: 'createdAt', label: '创建日期', type: 'date' },
]

export const ACCOUNT_FIELDS: FilterField[] = [
  { key: 'accountCode', label: '科目编码', type: 'text' },
  { key: 'accountName', label: '科目名称', type: 'text' },
  { key: 'accountType', label: '科目类型', type: 'enum', options: [
    { value: 'asset', label: '资产' }, { value: 'liability', label: '负债' },
    { value: 'equity', label: '权益' }, { value: 'income', label: '收入' }, { value: 'expense', label: '费用' },
  ] },
  { key: 'direction', label: '借贷方向', type: 'enum', options: [
    { value: 'debit', label: '借' }, { value: 'credit', label: '贷' },
  ] },
  { key: 'level', label: '层级', type: 'number' },
  { key: 'isLeaf', label: '末级', type: 'enum', options: boolOptions },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'remark', label: '备注', type: 'text' },
]

export const AR_INVOICE_FIELDS: FilterField[] = [
  { key: 'invoiceNo', label: '发票号', type: 'text' },
  { key: 'customerName', label: '客户', type: 'text' },
  { key: 'amount', label: '金额', type: 'number' },
  { key: 'receivedAmount', label: '已收金额', type: 'number' },
  { key: 'currency', label: '币种', type: 'text' },
  { key: 'status', label: '状态', type: 'text' },
  { key: 'invoiceDate', label: '开票日期', type: 'date' },
  { key: 'dueDate', label: '到期日期', type: 'date' },
]

export const AP_INVOICE_FIELDS: FilterField[] = AR_INVOICE_FIELDS.map(f =>
  f.key === 'customerName' ? { ...f, key: 'supplierName', label: '供应商' } : f
).map(f => f.key === 'receivedAmount' ? { ...f, key: 'paidAmount', label: '已付金额' } : f)

export const PERIOD_FIELDS: FilterField[] = [
  { key: 'periodCode', label: '期间编码', type: 'text' },
  { key: 'year', label: '年份', type: 'number' },
  { key: 'month', label: '月份', type: 'number' },
  { key: 'status', label: '状态', type: 'enum', options: [
    { value: 'open', label: '已开启' }, { value: 'closed', label: '已关账' },
  ] },
  { key: 'closedAt', label: '关账日期', type: 'date' },
]

export const TRIAL_BALANCE_FIELDS: FilterField[] = [
  { key: 'accountCode', label: '科目编码', type: 'text' },
  { key: 'accountName', label: '科目名称', type: 'text' },
  { key: 'direction', label: '方向', type: 'text' },
  { key: 'debitTotal', label: '借方发生', type: 'number' },
  { key: 'creditTotal', label: '贷方发生', type: 'number' },
  { key: 'balance', label: '余额', type: 'number' },
]

export const PRODUCT_COST_FIELDS: FilterField[] = [
  { key: 'objectCode', label: '成本对象编码', type: 'text' },
  { key: 'objectName', label: '成本对象', type: 'text' },
  { key: 'version', label: '版本', type: 'text' },
  { key: 'materialCost', label: '直接材料', type: 'number' },
  { key: 'laborCost', label: '直接人工', type: 'number' },
  { key: 'overheadCost', label: '制造费用', type: 'number' },
  { key: 'totalCost', label: '总成本', type: 'number' },
  { key: 'price', label: '售价', type: 'number' },
  { key: 'grossMargin', label: '毛利率', type: 'number' },
]
